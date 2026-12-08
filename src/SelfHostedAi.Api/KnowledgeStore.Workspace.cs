using Dapper;
using Microsoft.Data.Sqlite;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalLens;

public sealed partial class KnowledgeStore
{
    static void InitializeWorkspace(SqliteConnection db)
    {
        using var tx = db.BeginTransaction();
        db.Execute("""
            CREATE TABLE IF NOT EXISTS Collections (Id TEXT PRIMARY KEY,Name TEXT NOT NULL UNIQUE COLLATE NOCASE);
            CREATE TABLE IF NOT EXISTS DocumentCollections (
                DocumentId TEXT PRIMARY KEY REFERENCES Documents(Id) ON DELETE CASCADE,
                CollectionId TEXT NOT NULL REFERENCES Collections(Id) ON DELETE CASCADE);
            CREATE INDEX IF NOT EXISTS IX_DocumentCollections_Collection ON DocumentCollections(CollectionId);
            CREATE TABLE IF NOT EXISTS Originals (
                DocumentId TEXT PRIMARY KEY REFERENCES Documents(Id) ON DELETE CASCADE,Content BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS Conversations (
                Id TEXT PRIMARY KEY,Title TEXT NOT NULL,SearchTitle TEXT NOT NULL,
                CollectionId TEXT REFERENCES Collections(Id) ON DELETE SET NULL,CreatedAt TEXT NOT NULL,UpdatedAt TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Messages (
                Sequence INTEGER PRIMARY KEY AUTOINCREMENT,Id TEXT NOT NULL UNIQUE,
                ConversationId TEXT NOT NULL REFERENCES Conversations(Id) ON DELETE CASCADE,
                TurnId TEXT NOT NULL,Role TEXT NOT NULL,Content TEXT NOT NULL,SearchContent TEXT NOT NULL,
                SourcesJson TEXT NOT NULL,Status TEXT NOT NULL,Error TEXT,CreatedAt TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_Messages_Conversation ON Messages(ConversationId,Sequence);
            CREATE INDEX IF NOT EXISTS IX_Messages_Turn ON Messages(TurnId);
            """, transaction: tx);
        tx.Commit();
    }

    static string ValidName(string? name, int maximum = 80)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > maximum || name.Any(char.IsControl)) throw new ArgumentException($"Use a name of 1–{maximum} characters without control characters.");
        return name;
    }

    static void EnsureCollection(SqliteConnection db, string? id, SqliteTransaction? tx = null)
    {
        if (id != null && db.ExecuteScalar<int>("SELECT COUNT(*) FROM Collections WHERE Id=@id", new { id }, tx) == 0) throw new ArgumentException("Collection not found. Refresh the library and choose an existing collection.");
    }

    public bool CollectionExists(string id) { using var db = Open(); return db.ExecuteScalar<int>("SELECT COUNT(*) FROM Collections WHERE Id=@id", new { id }) > 0; }
    public List<CollectionInfo> ListCollections()
    {
        using var db = Open();
        return db.Query<CollectionInfo>("SELECT c.Id,c.Name,(SELECT COUNT(*) FROM DocumentCollections m WHERE m.CollectionId=c.Id) AS DocumentCount FROM Collections c ORDER BY c.Name COLLATE NOCASE").ToList();
    }
    public CollectionInfo CreateCollection(string name)
    {
        name = ValidName(name);
        using var db = Open(); using var tx = db.BeginTransaction();
        var names = db.Query<string>("SELECT Name FROM Collections", transaction: tx).ToList();
        if (names.Count >= 100) throw new ArgumentException("Collection limit reached (100).");
        if (names.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("A collection with this name already exists.");
        var collection = new CollectionInfo { Id = Guid.NewGuid().ToString("N"), Name = name };
        db.Execute("INSERT INTO Collections VALUES (@Id,@Name)", collection, tx); tx.Commit(); return collection;
    }
    public bool RenameCollection(string id, string name)
    {
        name = ValidName(name);
        using var db = Open(); using var tx = db.BeginTransaction();
        if (db.Query<string>("SELECT Name FROM Collections WHERE Id<>@id", new { id }, tx).Contains(name, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("A collection with this name already exists.");
        var changed = db.Execute("UPDATE Collections SET Name=@name WHERE Id=@id", new { id, name }, tx) > 0;
        tx.Commit(); return changed;
    }
    public bool DeleteCollection(string id)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        if (db.ExecuteScalar<int>("SELECT COUNT(*) FROM Messages m JOIN Conversations c ON c.Id=m.ConversationId WHERE c.CollectionId=@id AND m.Status='streaming'", new { id }, tx) > 0) throw new WorkspaceConflictException("Wait for the current answer before removing its collection.");
        var changed = db.Execute("DELETE FROM Collections WHERE Id=@id", new { id }, tx) > 0;
        tx.Commit(); return changed;
    }
    public bool AssignCollection(string documentId, string? collectionId)
    {
        using var db = Open(); using var tx = db.BeginTransaction(); EnsureCollection(db, collectionId, tx);
        if (db.ExecuteScalar<int>("SELECT COUNT(*) FROM Documents WHERE Id=@documentId", new { documentId }, tx) == 0) return false;
        var previousCollection = db.QuerySingleOrDefault<string>("SELECT CollectionId FROM DocumentCollections WHERE DocumentId=@documentId", new { documentId }, tx);
        if (previousCollection == collectionId) { tx.Commit(); return true; }
        if (db.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM Messages m JOIN Conversations c ON c.Id=m.ConversationId
            WHERE m.Status='streaming' AND (c.CollectionId IS NULL OR c.CollectionId=@previousCollection OR c.CollectionId=@collectionId)
            """, new { previousCollection, collectionId }, tx) > 0) throw new WorkspaceConflictException("Wait for the current answer before moving a document into or out of its collection.");
        db.Execute("DELETE FROM DocumentCollections WHERE DocumentId=@documentId", new { documentId }, tx);
        if (collectionId != null) db.Execute("INSERT INTO DocumentCollections VALUES (@documentId,@collectionId)", new { documentId, collectionId }, tx);
        tx.Commit(); return true;
    }
    public byte[]? GetOriginal(string id) { using var db = Open(); return db.QuerySingleOrDefault<byte[]>("SELECT Content FROM Originals WHERE DocumentId=@id", new { id }); }
    public void AttachOriginal(string id, byte[] content)
    {
        var doc = Get(id) ?? throw new ArgumentException("Source not found.");
        if (doc.Kind != "pdf") throw new ArgumentException("Only PDF documents can have a PDF original.");
        var original = DocumentReader.Read(doc.Name, content);
        var storedPages = JsonSerializer.Deserialize<List<string>>(doc.PagesJson) ?? [];
        var newPages = JsonSerializer.Deserialize<List<string>>(original.PagesJson) ?? [];
        static string Normal(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"\s+", "");
        if (storedPages.Count != newPages.Count || storedPages.Where((page, i) => Normal(page) != Normal(newPages[i])).Any()) throw new ArgumentException("This PDF does not match the stored text and pages. Attach the same original, or upload it as a new document.");
        using var db = Open();
        db.Execute("INSERT INTO Originals (DocumentId,Content) VALUES (@id,@content) ON CONFLICT(DocumentId) DO UPDATE SET Content=excluded.Content", new { id, content });
    }

    public ConversationInfo CreateConversation(string? title, string? collectionId)
    {
        title = ValidName(title ?? "New conversation", 120);
        using var db = Open(); using var tx = db.BeginTransaction(); EnsureCollection(db, collectionId, tx);
        if (db.ExecuteScalar<int>("SELECT COUNT(*) FROM Conversations", transaction: tx) >= 200) throw new ArgumentException("Conversation limit reached (200). Export and remove older chats first.");
        var conversation = new ConversationInfo { Id = Guid.NewGuid().ToString("N"), Title = title, CollectionId = collectionId, CreatedAt = DateTimeOffset.UtcNow.ToString("O"), UpdatedAt = DateTimeOffset.UtcNow.ToString("O") };
        db.Execute("INSERT INTO Conversations VALUES (@Id,@Title,@search,@CollectionId,@CreatedAt,@UpdatedAt)", new { conversation.Id, conversation.Title, search = title.ToLowerInvariant(), conversation.CollectionId, conversation.CreatedAt, conversation.UpdatedAt }, tx);
        tx.Commit(); return conversation;
    }
    public List<ConversationInfo> ListConversations(string? query = null)
    {
        if (query?.Length > 200) throw new ArgumentException("Search is limited to 200 characters.");
        using var db = Open();
        return db.Query<ConversationInfo>("""
            SELECT c.Id,c.Title,c.CollectionId,c.CreatedAt,c.UpdatedAt,(SELECT COUNT(*) FROM Messages m WHERE m.ConversationId=c.Id) AS MessageCount
            FROM Conversations c WHERE @query='' OR instr(c.SearchTitle,@query)>0 OR EXISTS(
                SELECT 1 FROM Messages m WHERE m.ConversationId=c.Id AND instr(m.SearchContent,@query)>0)
            ORDER BY c.UpdatedAt DESC LIMIT 200
            """, new { query = query?.Trim().ToLowerInvariant() ?? "" }).ToList();
    }
    public SavedConversation? GetConversation(string id)
    {
        using var db = Open();
        var conversation = db.QuerySingleOrDefault<SavedConversation>("SELECT Id,Title,CollectionId,CreatedAt,UpdatedAt FROM Conversations WHERE Id=@id", new { id });
        if (conversation == null) return null;
        conversation.Messages = db.Query<SavedMessage>("SELECT Id,Role,Content,SourcesJson,Status,Error,CreatedAt FROM Messages WHERE ConversationId=@id ORDER BY Sequence", new { id }).ToList();
        conversation.MessageCount = conversation.Messages.Count; return conversation;
    }
    public bool RenameConversation(string id, string title)
    {
        title = ValidName(title, 120); using var db = Open();
        return db.Execute("UPDATE Conversations SET Title=@title,SearchTitle=@search,UpdatedAt=@now WHERE Id=@id", new { id, title, search = title.ToLowerInvariant(), now = DateTimeOffset.UtcNow.ToString("O") }) > 0;
    }
    public bool DeleteConversation(string id)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        if (db.ExecuteScalar<int>("SELECT COUNT(*) FROM Messages WHERE ConversationId=@id AND Status='streaming'", new { id }, tx) > 0) throw new WorkspaceConflictException("Stop the current answer before deleting this conversation.");
        var changed = db.Execute("DELETE FROM Conversations WHERE Id=@id", new { id }, tx) > 0; tx.Commit(); return changed;
    }
    public SavedTurn BeginTurn(string conversationId, string question)
    {
        using var db = Open(); using var tx = db.BeginTransaction();
        var conversation = db.QuerySingleOrDefault<ConversationInfo>("SELECT * FROM Conversations WHERE Id=@conversationId", new { conversationId }, tx) ?? throw new ArgumentException("Conversation not found.");
        if (db.ExecuteScalar<int>("SELECT COUNT(*) FROM Messages WHERE ConversationId=@conversationId AND Status='streaming'", new { conversationId }, tx) > 0) throw new WorkspaceConflictException("This conversation is already generating an answer.");
        var count = db.ExecuteScalar<int>("SELECT COUNT(*) FROM Messages WHERE ConversationId=@conversationId", new { conversationId }, tx);
        if (count >= 500) throw new ArgumentException("Conversation limit reached (250 questions). Start a new conversation.");
        var history = db.Query<HistoryMessage>("""
            SELECT m.Role,m.Content FROM Messages m WHERE m.ConversationId=@conversationId AND m.Status='complete'
            AND EXISTS(SELECT 1 FROM Messages a WHERE a.TurnId=m.TurnId AND a.Role='assistant' AND a.Status='complete')
            ORDER BY m.Sequence DESC LIMIT 8
            """, new { conversationId }, tx).Reverse().ToList();
        var user = Guid.NewGuid().ToString("N"); var assistant = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow.ToString("O");
        db.Execute("""
            INSERT INTO Messages (Id,ConversationId,TurnId,Role,Content,SearchContent,SourcesJson,Status,CreatedAt)
            VALUES (@user,@conversationId,@user,'user',@question,@search,'[]','complete',@now),
                   (@assistant,@conversationId,@user,'assistant','','','[]','streaming',@now)
            """, new { user, assistant, conversationId, question, search = question.ToLowerInvariant(), now }, tx);
        var title = count == 0 && conversation.Title == "New conversation" ? question.Replace('\n', ' ').Replace('\r', ' ').Trim()[..Math.Min(80, question.Trim().Length)] : conversation.Title;
        db.Execute("UPDATE Conversations SET Title=@title,SearchTitle=@search,UpdatedAt=@now WHERE Id=@conversationId", new { conversationId, title, search = title.ToLowerInvariant(), now }, tx);
        tx.Commit(); return new(user, assistant, history);
    }
    public void SaveTurn(string assistantId, string content, List<Evidence> sources, string status, string? error = null)
    {
        if (content.Length > 64_000) throw new ArgumentException("Answer exceeded the saved-message size limit.");
        if (status is not ("streaming" or "complete" or "failed" or "interrupted")) throw new ArgumentException("Invalid message status.");
        using var db = Open(); using var tx = db.BeginTransaction();
        db.Execute("UPDATE Messages SET Content=@content,SearchContent=@search,SourcesJson=@sources,Status=@status,Error=@error WHERE Id=@assistantId AND Role='assistant'", new { assistantId, content, search = content.ToLowerInvariant(), sources = JsonSerializer.Serialize(sources), status, error }, tx);
        db.Execute("UPDATE Conversations SET UpdatedAt=@now WHERE Id=(SELECT ConversationId FROM Messages WHERE Id=@assistantId)", new { assistantId, now = DateTimeOffset.UtcNow.ToString("O") }, tx);
        tx.Commit();
    }
    public string? ExportConversation(string id)
    {
        var conversation = GetConversation(id); if (conversation == null) return null;
        static string Label(string value) => value.Replace("\n", " ").Replace("\r", " ").Replace("<", "&lt;").Replace(">", "&gt;");
        var output = new StringBuilder().AppendLine($"# {Label(conversation.Title)}").AppendLine().AppendLine($"Exported from LocalLens · {DateTimeOffset.UtcNow:yyyy-MM-dd}").AppendLine();
        foreach (var message in conversation.Messages)
        {
            output.AppendLine(message.Role == "user" ? "## You" : "## LocalLens").AppendLine().AppendLine(message.Content).AppendLine();
            if (message.Error != null) output.AppendLine($"> {Label(message.Error)}").AppendLine();
            foreach (var source in message.Sources)
            {
                output.AppendLine($"### Source [{source.Number}] — {Label(source.Name)}").AppendLine(source.Page is { } page ? $"Page {page}" : $"Lines {source.StartLine}–{source.EndLine}").AppendLine();
                foreach (var line in source.Text.Split('\n')) output.AppendLine($"> {line}");
                output.AppendLine();
            }
        }
        return output.ToString();
    }
}
