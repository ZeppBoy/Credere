using Credere.Api.Composition;
using Credere.Api.OpenApi;
using Credere.Modules.Ai;
using Credere.Modules.Documents;
using Credere.Modules.Origination;
using Credere.Modules.Reporting;
using Credere.Modules.Servicing;
using NodaTime;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IClock>(SystemClock.Instance);

builder.Services
    .AddOriginationModule(builder.Configuration)
    .AddServicingModule(builder.Configuration)
    .AddDocumentsModule(builder.Configuration)
    .AddReportingModule(builder.Configuration)
    .AddAiModule(builder.Configuration);

builder.Services
    .AddCredereAuthentication(builder.Configuration)
    .AddCredereEventDelivery(builder.Configuration);

builder.Services.AddCredereOpenApi();

var app = builder.Build();

app.MapGet("/health", () => TypedResults.Ok(new HealthResponse("ok")));

app.MapOpenApi();

app.MapCredereEndpoints();

await app.RunAsync().ConfigureAwait(false);
