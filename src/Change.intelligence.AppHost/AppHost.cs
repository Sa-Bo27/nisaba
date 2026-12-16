using System.Security.Cryptography;

// Orchestration de développement uniquement : en production, l'agent est un exécutable autonome
// qui sert lui-même l'interface (wwwroot) sur 127.0.0.1.
var builder = DistributedApplication.CreateBuilder(args);

// Jeton éphémère, propre à cette session de développement : les liens du tableau de bord Aspire
// ouvrent l'interface directement, et le fichier ui-token de l'utilisateur n'est pas modifié.
var uiToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

builder.AddProject<Projects.ChangeIntelligence_Agent>("agent")
    .WithEnvironment("NISABA_UI_TOKEN", uiToken)
    // L'agent choisit lui-même son adresse (127.0.0.1:47820, cf. uiPort) : point d'accès non relayé.
    .WithHttpEndpoint(port: 47820, isProxied: false, name: "ui")
    // Adresse explicite : Aspire affiche sinon « agent-change-intelligence.dev.localhost », un nom que l'agent refuse
    // (seuls 127.0.0.1, localhost et [::1] sont acceptés, protection contre le DNS rebinding) : réponse 421.
    .WithUrlForEndpoint("ui", url =>
    {
        url.Url = $"http://127.0.0.1:47820/#token={uiToken}";
        url.DisplayText = "Interface (build servi par l'agent)";
    });

// Interface en rechargement à chaud : ng serve relaie /api vers l'agent (proxy.conf.json).
builder.AddJavaScriptApp("ui", "../frontend", "start")
    .WithHttpEndpoint(port: 4200, isProxied: false)
    // localhost (et non 127.0.0.1) : ng serve n'écoute qu'en IPv6 ([::1]). Le proxy /api transmet ce nom à l'agent,
    // qui refuserait « ui-change-intelligence.dev.localhost ».
    .WithUrlForEndpoint("http", url =>
    {
        url.Url = $"http://localhost:4200/#token={uiToken}";
        url.DisplayText = "Interface (ng serve)";
    });

builder.Build().Run();
