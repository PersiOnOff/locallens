using Microsoft.AspNetCore.RateLimiting;
using LocalLens;
using Microsoft.AspNetCore.Http.Features;
using System.Text.Json;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
var options = builder.Configuration.GetSection("Lens").Get<LensOptions>() ?? new LensOptions();
if (!Uri.TryCreate(options.OllamaUrl, UriKind.Absolute, out var ollamaUri) || ollamaUri.Scheme is not ("http" or "https")) throw new InvalidOperationException("Lens:OllamaUrl must be an HTTP URL.");
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<KnowledgeStore>();
builder.Services.AddSingleton<OllamaService>();
builder.Services.AddHostedService<IndexingWorker>();
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = LensOptions.MaxUploadBytes + 65536);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = LensOptions.MaxUploadBytes + 65536);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddConcurrencyLimiter("chat", limit => { limit.PermitLimit = 1; limit.QueueLimit = 0; });
    o.AddConcurrencyLimiter("ingest", limit => { limit.PermitLimit = 1; limit.QueueLimit = 0; });
});
var app = builder.Build();
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    // Same-origin writes only: local document and repository access must not be callable by another website.
    if (context.Request.Method is not ("GET" or "HEAD" or "OPTIONS") && context.Request.Headers.TryGetValue("Origin", out var origin))
    {
        if (!Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var source) || source.Authority != context.Request.Host.Value) { context.Response.StatusCode = 403; return; }
    }
    try { await next(); }
    catch (WorkspaceConflictException e)
    {
        if (context.Response.HasStarted) throw;
        context.Response.StatusCode = 409;
        await context.Response.WriteAsJsonAsync(new { error = e.Message });
    }
    catch (Exception e) when (e is ArgumentException or BadHttpRequestException or InvalidDataException)
    {
        if (context.Response.HasStarted) throw;
        context.Response.StatusCode = e is BadHttpRequestException bad ? bad.StatusCode : 400;
        await context.Response.WriteAsJsonAsync(new { error = e is ArgumentException ? e.Message : "Invalid request or upload too large." });
    }
});
app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/health", async (OllamaService ollama, CancellationToken ct) => Results.Ok(new { app = "LocalLens", ollama = await ollama.Health(ct), maxUploadMb = 20, repositoryRootConfigured = Directory.Exists(options.RepositoryRoot) }));
app.MapGet("/api/documents", (string? collectionId, KnowledgeStore store) => Results.Ok(store.List(collectionId: collectionId).Select(d => new { d.Id, d.Name, d.Kind, d.GroupName, d.RelativePath, d.Status, d.Error, d.Progress, d.ChunkCount, d.Size, d.Model, d.CreatedAt, d.CollectionId, d.HasOriginal, needsReindex = d.Status == "ready" && d.Model != options.EmbeddingModel })));
app.MapGet("/api/documents/{id}", (string id, KnowledgeStore store) => store.Get(id) is { } doc ? Results.Ok(doc) : Results.NotFound(new { error = "Source not found." }));
app.MapDelete("/api/documents/{id}", (string id, KnowledgeStore store) => store.Delete(id) ? Results.NoContent() : Results.NotFound());
app.MapPost("/api/documents/{id}/retry", (string id, KnowledgeStore store) => store.Retry(id) ? Results.Accepted() : Results.BadRequest(new { error = "Source does not exist or is already indexing." })).RequireRateLimiting("ingest");
app.MapPost("/api/documents", async (HttpRequest request, KnowledgeStore store, CancellationToken ct) =>
{
    if (!request.HasFormContentType) return Results.BadRequest(new { error = "Upload a multipart form with a file field." });
    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile("file");
    if (file == null || file.Length <= 0 || file.Length > LensOptions.MaxUploadBytes) return Results.BadRequest(new { error = "Choose a file between 1 byte and 20 MB." });
    using var memory = new MemoryStream(); await file.CopyToAsync(memory, ct);
    var bytes = memory.ToArray();
    var doc = DocumentReader.Read(file.FileName, bytes);
    store.Add(doc, doc.Kind == "pdf" ? bytes : null, form["collectionId"].FirstOrDefault());
    return Results.Accepted($"/api/documents/{doc.Id}", new { doc.Id, doc.Name, doc.Status });
}).DisableAntiforgery().RequireRateLimiting("ingest");
app.MapPost("/api/repositories", (RepositoryRequest request, KnowledgeStore store) =>
{
    if (!Directory.Exists(options.RepositoryRoot)) return Results.BadRequest(new { error = "Repository root is unavailable. Configure Lens:RepositoryRoot or the Compose repository mount." });
    var root = RepositoryScanner.Resolve(options.RepositoryRoot, request.Path ?? ".");
    if (!Directory.Exists(root)) return Results.BadRequest(new { error = "Repository directory not found." });
    if (request.CollectionId != null && !store.CollectionExists(request.CollectionId)) return Results.BadRequest(new { error = "Collection not found." });
    var existing = store.List(collectionId: request.CollectionId); var added = 0; var skipped = 0; var errors = new List<object>();
    var group = "Repository: " + (string.IsNullOrWhiteSpace(request.Path) || request.Path == "." ? new DirectoryInfo(root).Name : request.Path.Replace('\\', '/'));
    foreach (var file in RepositoryScanner.Files(root).Take(2001))
    {
        if (added + skipped >= 2000 || existing.Count + added >= LensOptions.MaxDocuments) { errors.Add(new { name = "repository", error = "Import stopped at the library or scan limit." }); break; }
        var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
        if (existing.Any(d => d.GroupName == group && d.RelativePath == relative)) { skipped++; continue; }
        try
        {
            if (new FileInfo(file).Length > LensOptions.MaxUploadBytes) throw new ArgumentException("File exceeds 20 MB.");
            var bytes = File.ReadAllBytes(file);
            var document = DocumentReader.Read(Path.GetFileName(file), bytes, group, relative);
            store.Add(document, document.Kind == "pdf" ? bytes : null, request.CollectionId); added++;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { skipped++; errors.Add(new { name = relative, error = e is ArgumentException ? e.Message : "Cannot read this file." }); }
    }
    return Results.Accepted(value: new { added, skipped, errors });
}).RequireRateLimiting("ingest");
app.MapGet("/api/graph", (string? collectionId, KnowledgeStore store) => Results.Ok(FileGraph.Build(store.List(includeContent: true, collectionId: collectionId))));
app.MapWorkspace();
app.MapChat(options);
app.MapFallback((HttpContext context) => context.Request.Path.StartsWithSegments("/api") ? Results.NotFound() : File.Exists(Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html")) ? Results.File(Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html"), "text/html") : Results.NotFound(new { error = "Frontend not built. Run the Vite client or use Docker Compose." }));
app.Run();
