using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Digests;
using Microsoft.Agents.AI.Workflows;

namespace ChangeIntelligence.Infrastructure.Ai.Workflows;

/// <summary>
/// Workflow Agent Framework d'un rapport, reconstruit à chaque job :
/// <c>prepare</c> (code) → un exécuteur RepoSummarizer par dépôt (fan-out, une conversation isolée chacun)
/// → <c>collect</c> (fan-in, code) qui valide les résumés puis appelle OverviewWriter avec ces seuls résumés.
/// L'enchaînement est fixé par le code : le modèle ne choisit jamais l'étape suivante, et aucun point de
/// reprise n'est écrit sur disque (il contiendrait des extraits de l'historique).
/// </summary>
public sealed class AgentFrameworkDigestPipeline(DigestModelClient client) : IDigestPipeline
{
    public async Task<DigestPipelineResult> RunAsync(DigestPipelineInput input, IProgress<DigestStepUpdate> progress, CancellationToken cancellationToken)
    {
        if (input.Repositories.Count == 0)
        {
            return new DigestPipelineResult([], null, null, TimeSpan.Zero);
        }

        var tasks = input.Repositories.Select((r, i) => new RepositoryTask(i, r)).ToList();
        var prepare = new FunctionExecutor<DigestPipelineInput>(
            "prepare",
            async (message, context, ct) =>
            {
                foreach (var task in tasks)
                {
                    await context.SendMessageAsync(task, ct).ConfigureAwait(false);
                }
            },
            sentMessageTypes: [typeof(RepositoryTask)]);
        var summarizers = tasks.Select(t => (ExecutorBinding)new RepositorySummaryExecutor($"repo-{t.Index}", client, input.Language, progress, cancellationToken)).ToList();
        var collect = new CollectExecutor(input, client, progress, cancellationToken);

        var workflow = new WorkflowBuilder(prepare)
            .WithName("digest")
            .AddFanOutEdge<RepositoryTask>(prepare, summarizers, (task, _) => [task!.Index])
            .AddFanInBarrierEdge(summarizers, collect)
            .WithOutputFrom(collect)
            .Build();

        await using var run = await InProcessExecution.RunStreamingAsync(workflow, input, cancellationToken: cancellationToken).ConfigureAwait(false);
        await foreach (var evt in run.WatchStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            switch (evt)
            {
                case WorkflowOutputEvent output when output.Is<DigestPipelineResult>(out var result):
                    return result;
                case ExecutorFailedEvent or WorkflowErrorEvent:
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new InvalidOperationException($"Workflow interrompu : {(evt.Data as Exception)?.GetBaseException().Message ?? "erreur inconnue"}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("Le workflow s'est terminé sans produire de rapport.");
    }

    internal sealed record RepositoryTask(int Index, RepositoryPrompt Prompt);

    internal sealed class RepositorySummaryExecutor(
        string id, DigestModelClient client, DigestLanguage language, IProgress<DigestStepUpdate> progress, CancellationToken jobToken)
        : Executor<RepositoryTask, RepoSummaryOutcome>(id)
    {
        public override async ValueTask<RepoSummaryOutcome> HandleAsync(RepositoryTask message, IWorkflowContext context, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, jobToken);
            var repositoryId = message.Prompt.RepositoryId;
            progress.Report(new DigestStepUpdate(repositoryId, DigestStepState.Running));
            var (summary, error, duration) = await client.SummarizeRepositoryAsync(message.Prompt.Text, language, linked.Token).ConfigureAwait(false);
            progress.Report(new DigestStepUpdate(repositoryId, summary is null ? DigestStepState.Failed : DigestStepState.Succeeded, error));
            return new RepoSummaryOutcome(repositoryId, summary, error, duration);
        }
    }

    [YieldsOutput(typeof(DigestPipelineResult))]
    internal sealed class CollectExecutor(
        DigestPipelineInput input, DigestModelClient client, IProgress<DigestStepUpdate> progress, CancellationToken jobToken)
        : Executor<RepoSummaryOutcome>("collect")
    {
        private readonly List<RepoSummaryOutcome> _outcomes = [];

        public override async ValueTask HandleAsync(RepoSummaryOutcome message, IWorkflowContext context, CancellationToken cancellationToken)
        {
            _outcomes.Add(message);
            if (_outcomes.Count < input.Repositories.Count)
            {
                return;
            }

            // Ordre du rapport = ordre de la demande, quel que soit l'ordre d'arrivée.
            var ordered = input.Repositories.Select(r => _outcomes.First(o => o.RepositoryId == r.RepositoryId)).ToList();
            var summaries = input.Repositories
                .Zip(ordered)
                .Where(p => p.Second.Summary is not null)
                .Select(p => (p.First.RepositoryName, p.Second.Summary!))
                .ToList();

            DigestOverview? overview = null;
            string? error = null;
            var duration = TimeSpan.Zero;
            if (input.Repositories.Count > 1)
            {
                if (summaries.Count >= 2)
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, jobToken);
                    progress.Report(new DigestStepUpdate(null, DigestStepState.Running));
                    var overviewInput = DigestPromptBuilder.BuildOverviewInput(summaries, input.Period, input.Language);
                    (overview, error, duration) = await client.WriteOverviewAsync(overviewInput, input.Language, linked.Token).ConfigureAwait(false);
                    progress.Report(new DigestStepUpdate(null, overview is null ? DigestStepState.Failed : DigestStepState.Succeeded, error));
                }
                else
                {
                    progress.Report(new DigestStepUpdate(null, DigestStepState.Skipped));
                }
            }

            await context.YieldOutputAsync(new DigestPipelineResult(ordered, overview, error, duration), cancellationToken).ConfigureAwait(false);
        }
    }
}
