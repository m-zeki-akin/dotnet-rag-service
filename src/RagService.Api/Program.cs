using RagService.Core.Answering;
using RagService.Core.Ingestion;
using RagService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRagServices(builder.Configuration, builder.Environment.ContentRootPath);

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

// Answers a question from the ingested documents, with citations; refuses when the documents do not support an answer.
app.MapPost("/ask", async (AskRequest request, AskService ask, CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(request.Question))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["question"] = ["Question is required."] });
        if (request.Question.Length > AskRequest.MaxQuestionLength)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["question"] = [$"Question must be at most {AskRequest.MaxQuestionLength} characters."] });
        return Results.Ok(await ask.AskAsync(request.Question, cancellationToken));
    })
    .WithName("Ask");

app.Run();

public sealed record AskRequest(string Question)
{
    public const int MaxQuestionLength = 1000;
}

public partial class Program;
