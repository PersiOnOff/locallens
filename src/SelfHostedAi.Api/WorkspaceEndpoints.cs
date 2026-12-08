using System.Text;

namespace LocalLens;

public static class WorkspaceEndpoints
{
    public static void MapWorkspace(this WebApplication app)
    {
        app.MapGet("/api/collections", (KnowledgeStore store) => Results.Ok(store.ListCollections()));
        app.MapPost("/api/collections", (CollectionRequest request, KnowledgeStore store) =>
        {
            var collection = store.CreateCollection(request.Name);
            return Results.Created($"/api/collections/{collection.Id}", collection);
        });
        app.MapPatch("/api/collections/{id}", (string id, CollectionRequest request, KnowledgeStore store) => store.RenameCollection(id, request.Name) ? Results.Ok() : Results.NotFound());
        app.MapDelete("/api/collections/{id}", (string id, KnowledgeStore store) => store.DeleteCollection(id) ? Results.NoContent() : Results.NotFound());
        app.MapPut("/api/documents/{id}/collection", (string id, AssignmentRequest request, KnowledgeStore store) => store.AssignCollection(id, request.CollectionId) ? Results.Ok(new { request.CollectionId }) : Results.NotFound());
        app.MapGet("/api/documents/{id}/original", (string id, KnowledgeStore store, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return store.GetOriginal(id) is { } bytes ? Results.File(bytes, "application/pdf", enableRangeProcessing: true) : Results.NotFound(new { error = "The original PDF is unavailable. Attach the matching original in the source preview." });
        });
        app.MapPut("/api/documents/{id}/original", async (string id, HttpRequest request, KnowledgeStore store, CancellationToken ct) =>
        {
            if (store.Get(id) == null) return Results.NotFound(new { error = "Source not found." });
            if (!request.HasFormContentType) return Results.BadRequest(new { error = "Upload the original PDF as a multipart file." });
            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file == null || file.Length == 0 || file.Length > LensOptions.MaxUploadBytes) return Results.BadRequest(new { error = "Choose a PDF between 1 byte and 20 MB." });
            using var memory = new MemoryStream(); await file.CopyToAsync(memory, ct);
            store.AttachOriginal(id, memory.ToArray());
            return Results.Ok(new { hasOriginal = true });
        }).DisableAntiforgery().RequireRateLimiting("ingest");

        app.MapGet("/api/conversations", (string? q, KnowledgeStore store) => Results.Ok(store.ListConversations(q)));
        app.MapPost("/api/conversations", (ConversationRequest request, KnowledgeStore store) =>
        {
            var conversation = store.CreateConversation(request.Title, request.CollectionId);
            return Results.Created($"/api/conversations/{conversation.Id}", conversation);
        });
        app.MapGet("/api/conversations/{id}", (string id, KnowledgeStore store) => store.GetConversation(id) is { } conversation ? Results.Ok(conversation) : Results.NotFound(new { error = "Conversation not found." }));
        app.MapPatch("/api/conversations/{id}", (string id, RenameRequest request, KnowledgeStore store) => store.RenameConversation(id, request.Title) ? Results.Ok(new { title = request.Title.Trim() }) : Results.NotFound());
        app.MapDelete("/api/conversations/{id}", (string id, KnowledgeStore store) => store.DeleteConversation(id) ? Results.NoContent() : Results.NotFound());
        app.MapGet("/api/conversations/{id}/export", (string id, KnowledgeStore store, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return store.ExportConversation(id) is { } text ? Results.File(Encoding.UTF8.GetBytes(text), "text/markdown; charset=utf-8", $"locallens-{id}.md") : Results.NotFound();
        });
    }
}
