using System.Text;
using System.Text.Json;

namespace LocalLens;

public static class ChatEndpoint
{
    public static void MapChat(this WebApplication app, LensOptions options)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        app.MapPost("/api/chat", async (ChatRequest request, KnowledgeStore store, OllamaService ollama, HttpContext context) =>
        {
            if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > 4000 || (request.History?.Length ?? 0) > 20 || (request.DocumentIds?.Length ?? 0) > 500)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { error = "Use a question of 1–4,000 characters, at most 20 history messages and 500 source IDs." }); return;
            }
            if (request.History?.Any(h => h.Content == null || h.Content.Length > 8000 || h.Role is not ("user" or "assistant")) == true) { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { error = "Invalid chat history." }); return; }
            var conversation = request.ConversationId == null ? null : store.GetConversation(request.ConversationId);
            if (request.ConversationId != null && conversation == null) { context.Response.StatusCode = 404; await context.Response.WriteAsJsonAsync(new { error = "Conversation not found." }); return; }
            var collectionId = conversation?.CollectionId ?? request.CollectionId;
            if (conversation != null && request.CollectionId != null && conversation.CollectionId != request.CollectionId) throw new ArgumentException("Start a new conversation to change its collection.");
            if (collectionId != null && !store.CollectionExists(collectionId)) throw new ArgumentException("Collection not found.");
            // Resolve collection scope before applying selected IDs. Empty scope must never mean 'all'.
            var documents = store.List(collectionId: collectionId).Where(d => request.DocumentIds == null || request.DocumentIds.Length == 0 || request.DocumentIds.Contains(d.Id)).ToList();
            var turn = conversation == null ? null : store.BeginTurn(conversation.Id, request.Question.Trim());
            var content = new StringBuilder(); var evidence = new List<Evidence>();
            var status = "failed"; string? error = null;
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";
            var ct = context.RequestAborted;
            async Task Send(string type, object data) { await context.Response.WriteAsync($"event: {type}\ndata: {JsonSerializer.Serialize(data, json)}\n\n", ct); await context.Response.Body.FlushAsync(ct); }
            void Persist() { if (turn != null) store.SaveTurn(turn.AssistantId, content.ToString(), evidence, status, error); }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromMinutes(5));
            try
            {
                if (turn != null) await Send("conversation", new { conversationId = conversation!.Id, turn.UserId, turn.AssistantId });
                if (!documents.Any(d => d.Status == "ready" && d.Model == options.EmbeddingModel))
                {
                    error = "No indexed sources match this collection, selection and embedding model. Upload documents or reindex the selected sources.";
                    await Send("error", new { message = error }); return;
                }
                var vector = await ollama.Embed(request.Question, true, timeout.Token);
                evidence = store.Search(vector, options.EmbeddingModel, documents.Select(d => d.Id).ToArray(), collectionId: collectionId);
                status = "streaming"; Persist();
                await Send("sources", evidence);
                if (evidence.Count == 0)
                {
                    content.Append("I could not find relevant evidence in the selected documents. Try a more specific question.");
                    await Send("token", new { text = content.ToString() });
                }
                else
                {
                    var lastSaved = Environment.TickCount64;
                    await foreach (var token in ollama.Chat(request.Question, turn?.History.ToArray() ?? request.History, evidence, timeout.Token))
                    {
                        if (content.Length + token.Length > 64_000) throw new InvalidOperationException("Answer size limit exceeded.");
                        content.Append(token);
                        if (Environment.TickCount64 - lastSaved >= 250) { Persist(); lastSaved = Environment.TickCount64; }
                        await Send("token", new { text = token });
                    }
                }
                status = "complete"; Persist();
                await Send("done", new { });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                status = "interrupted"; error = "Generation stopped or the connection closed.";
            }
            catch (Exception e)
            {
                status = "failed"; error = "Local model request failed or timed out. Check Ollama and the configured models, then try again.";
                app.Logger.LogWarning("Chat failed: {ErrorType}", e.GetType().Name);
                if (!ct.IsCancellationRequested) await Send("error", new { message = error });
                else { status = "interrupted"; error = "Generation stopped or the connection closed."; }
            }
            finally
            {
                // This does not depend on the response still being writable or the browser saving it.
                Persist();
            }
        }).RequireRateLimiting("chat");
    }
}
