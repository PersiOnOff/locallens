namespace LocalLens;

public class SourceDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string GroupName { get; set; } = "Uploads";
    public string RelativePath { get; set; } = "";
    public string Content { get; set; } = "";
    public string PagesJson { get; set; } = "[]";
    public string Status { get; set; } = "pending";
    public string? Error { get; set; }
    public int Progress { get; set; }
    public int ChunkCount { get; set; }
    public long Size { get; set; }
    public string Model { get; set; } = "";
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public string? CollectionId { get; set; }
    public bool HasOriginal { get; set; }
}
public record StoredChunk(string Id, string DocumentId, string Text, int StartLine, int EndLine, int? Page, string VectorJson);
public record Evidence(int Number, string ChunkId, string DocumentId, string Name, string Text, int StartLine, int EndLine, int? Page, double Score);
public record HistoryMessage(string Role, string Content);
public record ChatRequest(string Question, string[]? DocumentIds, HistoryMessage[]? History, string? ConversationId = null, string? CollectionId = null);
public record RepositoryRequest(string Path, string? CollectionId = null);
public record CollectionRequest(string Name);
public record AssignmentRequest(string? CollectionId);
public record ConversationRequest(string? Title = null, string? CollectionId = null);
public record RenameRequest(string Title);
public sealed class CollectionInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int DocumentCount { get; set; }
}
public class ConversationInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? CollectionId { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public int MessageCount { get; set; }
}
public sealed class SavedConversation : ConversationInfo
{
    public List<SavedMessage> Messages { get; set; } = [];
}
public sealed class SavedMessage
{
    public string Id { get; set; } = "";
    public string Role { get; set; } = "";
    public string Content { get; set; } = "";
    public string Status { get; set; } = "complete";
    public string? Error { get; set; }
    public string CreatedAt { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string SourcesJson { get; set; } = "[]";
    public List<Evidence> Sources => System.Text.Json.JsonSerializer.Deserialize<List<Evidence>>(SourcesJson) ?? [];
}
public record SavedTurn(string UserId, string AssistantId, List<HistoryMessage> History);
public sealed class WorkspaceConflictException(string message) : Exception(message);
public class LensOptions
{
    public string DataDirectory { get; set; } = "data";
    public string RepositoryRoot { get; set; } = "repositories";
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string ChatModel { get; set; } = "qwen2.5:3b";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    public const long MaxUploadBytes = 20 * 1024 * 1024;
    public const int MaxCharacters = 300_000;
    public const int MaxDocuments = 500;
}
