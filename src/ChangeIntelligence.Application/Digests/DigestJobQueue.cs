using System.Threading.Channels;
using ChangeIntelligence.Application.Ports;

namespace ChangeIntelligence.Application.Digests;

public enum DigestJobState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>Étape affichée pendant la génération : un dépôt (RepositoryId) ou la synthèse.</summary>
public sealed record DigestJobStep(long? RepositoryId, string Name, DigestStepState State, string? Error, long DurationMs);

/// <summary>État d'un job, tel que l'interface l'affiche (aucun contenu).</summary>
/// <param name="RetryOf">Rapport dont un dépôt est réessayé ; null pour un nouveau rapport.</param>
public sealed record DigestJobView(
    string Id,
    DigestJobState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? FinishedAtUtc,
    IReadOnlyList<DigestJobStep> Steps,
    long? DigestId,
    string? Error,
    long? RetryOf = null);

/// <summary>Génération d'un rapport en arrière-plan (hors requête HTTP) ; l'interface suit son avancement.</summary>
public sealed class DigestJob
{
    private readonly Lock _lock = new();
    private readonly List<DigestJobStep> _steps;
    private DigestJobState _state;
    private DateTimeOffset? _startedAtUtc;
    private DateTimeOffset? _finishedAtUtc;
    private long? _digestId;
    private string? _error;

    internal DigestJob(DigestPreview preview, DateTimeOffset createdAtUtc)
        : this(Guid.NewGuid().ToString("N"), preview, [.. preview.Repositories.Select(r => r.RepositoryId)], createdAtUtc, DigestJobState.Queued, InitialSteps(preview))
    {
    }

    private DigestJob(string id, DigestPreview? preview, IReadOnlyList<long> repositoryIds, DateTimeOffset createdAtUtc, DigestJobState state, List<DigestJobStep> steps)
    {
        Id = id;
        Preview = preview;
        RepositoryIds = repositoryIds;
        CreatedAtUtc = createdAtUtc;
        _state = state;
        _steps = steps;
    }

    public string Id { get; }

    /// <summary>Textes à envoyer au modèle ; null pour un job terminé rechargé depuis la base.</summary>
    public DigestPreview? Preview { get; }

    public IReadOnlyList<long> RepositoryIds { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public CancellationTokenSource Cancellation { get; } = new();

    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _state is DigestJobState.Queued or DigestJobState.Running;
            }
        }
    }

    public DateTimeOffset? FinishedAtUtc
    {
        get
        {
            lock (_lock)
            {
                return _finishedAtUtc;
            }
        }
    }

    public DigestJobView ToView()
    {
        lock (_lock)
        {
            return new DigestJobView(Id, _state, CreatedAtUtc, _startedAtUtc, _finishedAtUtc, [.. _steps], _digestId, _error, Preview?.Retry?.DigestId);
        }
    }

    /// <summary>État à enregistrer : l'aperçu n'est gardé que tant que le job peut encore être repris.</summary>
    public DigestJobRecord ToRecord()
    {
        lock (_lock)
        {
            var active = _state is DigestJobState.Queued or DigestJobState.Running;
            return new DigestJobRecord(Id, CreatedAtUtc, _state, RepositoryIds, active ? Preview : null, [.. _steps], _startedAtUtc, _finishedAtUtc, _digestId, _error);
        }
    }

    /// <summary>Job rechargé au démarrage : non terminé (repris depuis le début) ou terminé (affichage seulement).</summary>
    internal static DigestJob? Restore(DigestJobRecord record)
    {
        var active = record.State is DigestJobState.Queued or DigestJobState.Running;
        if (active && record.Preview is null)
        {
            return null; // Rien à reprendre.
        }

        var steps = active
            ? InitialSteps(record.Preview!)
            : [.. record.Steps];
        var job = new DigestJob(record.Id, active ? record.Preview : null, record.RepositoryIds, record.CreatedAtUtc, active ? DigestJobState.Queued : record.State, steps);
        if (!active)
        {
            job._startedAtUtc = record.StartedAtUtc;
            job._finishedAtUtc = record.FinishedAtUtc;
            job._digestId = record.DigestId;
            job._error = record.Error;
        }

        return job;
    }

    internal bool TryStart(DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_state != DigestJobState.Queued)
            {
                return false;
            }

            _state = DigestJobState.Running;
            _startedAtUtc = now;
            return true;
        }
    }

    internal void UpdateStep(DigestStepUpdate update, long durationMs = 0)
    {
        lock (_lock)
        {
            var index = _steps.FindIndex(s => s.RepositoryId == update.RepositoryId);
            if (index >= 0)
            {
                _steps[index] = _steps[index] with
                {
                    State = update.State,
                    Error = update.Error,
                    DurationMs = durationMs > 0 ? durationMs : _steps[index].DurationMs,
                };
            }
        }
    }

    /// <returns>false si le job était déjà terminé (annulé entre-temps, par exemple).</returns>
    internal bool Finish(DigestJobState state, DateTimeOffset now, long? digestId = null, string? error = null)
    {
        lock (_lock)
        {
            if (_state is DigestJobState.Succeeded or DigestJobState.Failed or DigestJobState.Cancelled)
            {
                return false;
            }

            _state = state;
            _finishedAtUtc = now;
            _digestId = digestId;
            _error = error;
            for (var i = 0; i < _steps.Count; i++)
            {
                if (_steps[i].State is DigestStepState.Pending or DigestStepState.Running)
                {
                    _steps[i] = _steps[i] with { State = DigestStepState.Skipped };
                }
            }

            return true;
        }
    }

    private static List<DigestJobStep> InitialSteps(DigestPreview preview)
    {
        var steps = preview.Repositories.Select(r => new DigestJobStep(r.RepositoryId, r.RepositoryName, DigestStepState.Pending, null, 0)).ToList();
        if (preview.OverviewPlanned)
        {
            steps.Add(new DigestJobStep(null, "overview", DigestStepState.Pending, null, 0));
        }

        return steps;
    }
}

public enum DigestEnqueueError
{
    /// <summary>Aperçu inconnu, expiré ou déjà utilisé : le refaire.</summary>
    PreviewExpired,

    /// <summary>Aucun commit sur la période pour les dépôts choisis.</summary>
    NoActivity,

    /// <summary>Un rapport portant sur l'un de ces dépôts est déjà en cours.</summary>
    Busy,

    /// <summary>Trop de rapports en attente.</summary>
    QueueFull,
}

/// <summary>
/// File des générations et registre de leur avancement. Un seul job est traité à la fois par <c>DigestWorker</c> :
/// un modèle local ne gagne rien à traiter plusieurs rapports en parallèle. Chaque job accepté est enregistré
/// (<see cref="IDigestJobStore"/>) : après un redémarrage, <see cref="RestoreAsync"/> reprend ceux qui n'étaient pas terminés.
/// </summary>
public sealed class DigestJobQueue(DigestPreviewService previews, IDigestJobStore jobStore, DigestSettings settings, TimeProvider timeProvider)
{
    /// <summary>Jobs en attente ou en cours au plus.</summary>
    public const int Capacity = 4;

    private readonly Channel<DigestJob> _channel = Channel.CreateUnbounded<DigestJob>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _lock = new();
    private readonly Dictionary<string, DigestJob> _jobs = new(StringComparer.Ordinal);

    public ChannelReader<DigestJob> Reader => _channel.Reader;

    public async Task<(DigestJob? Job, DigestEnqueueError? Error)> EnqueueAsync(string previewId, CancellationToken cancellationToken)
    {
        DigestJob job;
        lock (_lock)
        {
            Purge();
            var preview = previews.Peek(previewId);
            if (preview is null)
            {
                return (null, DigestEnqueueError.PreviewExpired);
            }

            if (preview.Repositories.Count == 0)
            {
                return (null, DigestEnqueueError.NoActivity);
            }

            var requested = preview.Repositories.Select(r => r.RepositoryId).ToHashSet();
            if (_jobs.Values.Any(j => j.IsActive && j.RepositoryIds.Any(requested.Contains)))
            {
                return (null, DigestEnqueueError.Busy);
            }

            if (_jobs.Values.Count(j => j.IsActive) >= Capacity)
            {
                return (null, DigestEnqueueError.QueueFull);
            }

            // Usage unique : l'aperçu n'est consommé qu'une fois le job accepté.
            if (previews.TryConsume(previewId) is not { } consumed)
            {
                return (null, DigestEnqueueError.PreviewExpired);
            }

            job = new DigestJob(consumed, timeProvider.GetUtcNow());
            _jobs[job.Id] = job;
        }

        // Enregistré avant d'être confié au worker : un redémarrage juste après ne perd pas le job.
        await jobStore.SaveJobAsync(job.ToRecord(), cancellationToken).ConfigureAwait(false);
        _channel.Writer.TryWrite(job);
        return (job, null);
    }

    /// <summary>Recharge les jobs enregistrés : les non terminés reprennent depuis le début, les autres restent consultables.</summary>
    /// <returns>Nombre de jobs repris.</returns>
    public async Task<int> RestoreAsync(CancellationToken cancellationToken)
    {
        var records = await jobStore.LoadJobsAsync(timeProvider.GetUtcNow() - settings.FinishedJobLifetime, cancellationToken).ConfigureAwait(false);
        var resumed = new List<DigestJob>();
        lock (_lock)
        {
            foreach (var record in records.OrderBy(r => r.CreatedAtUtc))
            {
                if (_jobs.ContainsKey(record.Id) || DigestJob.Restore(record) is not { } job)
                {
                    continue;
                }

                _jobs[job.Id] = job;
                if (job.IsActive)
                {
                    resumed.Add(job);
                }
            }
        }

        foreach (var job in resumed)
        {
            await jobStore.SaveJobAsync(job.ToRecord(), cancellationToken).ConfigureAwait(false);
            _channel.Writer.TryWrite(job);
        }

        return resumed.Count;
    }

    public DigestJobView? Get(string jobId)
    {
        lock (_lock)
        {
            return _jobs.TryGetValue(jobId, out var job) ? job.ToView() : null;
        }
    }

    /// <summary>Demande l'arrêt d'un job en attente ou en cours ; false s'il est inconnu ou déjà terminé.</summary>
    public async Task<bool> CancelAsync(string jobId, CancellationToken cancellationToken)
    {
        DigestJob? job;
        lock (_lock)
        {
            if (!_jobs.TryGetValue(jobId, out job) || !job.IsActive)
            {
                return false;
            }
        }

        if (job.Finish(DigestJobState.Cancelled, timeProvider.GetUtcNow()))
        {
            await job.Cancellation.CancelAsync().ConfigureAwait(false);
            await jobStore.SaveJobAsync(job.ToRecord(), cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private void Purge()
    {
        var limit = timeProvider.GetUtcNow() - settings.FinishedJobLifetime;
        foreach (var (id, job) in _jobs.Where(j => j.Value.FinishedAtUtc is { } finished && finished < limit).ToList())
        {
            _jobs.Remove(id);
            job.Cancellation.Dispose();
        }
    }
}
