using RagService.Api;
using RagService.Core.Ingestion;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRagIngestion(builder.Configuration, builder.Environment.ContentRootPath);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// Runs the ingestion pipeline over the configured document folder. Idempotent: unchanged documents are skipped.
app.MapPost("/ingest", async (IngestionPipeline pipeline, HttpContext http, CancellationToken cancellationToken) =>
    {
        await http.RequestServices.EnsureStorageCreatedAsync(app.Configuration, cancellationToken);
        return Results.Ok(await pipeline.RunAsync(cancellationToken));
    })
    .WithName("Ingest");

app.Run();

public partial class Program;
