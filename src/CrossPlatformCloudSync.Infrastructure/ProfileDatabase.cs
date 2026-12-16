using CrossPlatformCloudSync.Core;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace CrossPlatformCloudSync.Infrastructure;

public record Device(Guid Id, string Name)
{
    public static string DefaultName(Guid id) => "Device " + id.ToString("N")[..6];

    // A user-specified label must survive the rename unchanged.
    public static string DisplayName(Guid id, string name) =>
        name == "GameSync " + id.ToString("N")[..6] ? DefaultName(id) : name;
}
public record Account(string PermissionId, string SecretRef);
public record Known(ObjectInfo Info, Snapshot Version);
public record Pending(Guid OperationId, Guid? Base, string LocalHash, Snapshot Version, string Directory, string JsonId, string Stage, int Attempts, string? Backup = null);
public record Journal(Guid OperationId, Binding Before, Entry[] Old, Snapshot Target, string Backup, string Prepared, Delta Changes, int Step, string? Temp = null, bool Reversing = false);

// The names are the persisted v1 schema. Only these identifiers may be interpolated into SQL.
public enum StateTable
{
    Account, Device, Binding, KnownSnapshot, PendingOperation, ApplyJournal, Preference, Queue
}

public sealed class ProfileDatabase
{
    // Do not copy, rename or split a profile that may hold pending replacements,
    // relative references to a vault, or absolute paths to verified backups.
    public static string ProfileDirectory(string root) => ProductInfo.ProfilePath(root);
    public string Data { get; }
    readonly string connection;
    public ProfileDatabase(string path)
    {
        Data = FileTree.Full(path);
        Directory.CreateDirectory(Data);
        FileTree.SafeRoot(Data);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(Data, ProductInfo.DatabaseName), Pooling = false }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        long v = (long)cmd.ExecuteScalar()!;
        if (v > 1) throw new InvalidDataException("schema");
        if (v == 0)
        {
            using var tx = db.BeginTransaction();
            cmd.Transaction = tx;
            foreach (var table in Enum.GetValues<StateTable>())
            {
                cmd.CommandText = $"CREATE TABLE {table} (AccountId TEXT NOT NULL, GameId TEXT NOT NULL, Id TEXT NOT NULL, Body TEXT NOT NULL, PRIMARY KEY(AccountId,GameId,Id))";
                cmd.ExecuteNonQuery();
            }
            cmd.CommandText = "PRAGMA user_version=1";
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        if (Get<Device>(StateTable.Device, "") == null)
        {
            var id = Guid.NewGuid();
            Set(StateTable.Device, "", default, new Device(id, Device.DefaultName(id)));
        }
    }
    SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        db.Open();
        return db;
    }
    public Device Device
    {
        get
        {
            var device = Get<Device>(StateTable.Device, "")!;
            return device with { Name = Device.DisplayName(device.Id, device.Name) };
        }
    }
    public T? Get<T>(StateTable table, string account, Guid folderId = default, string id = "") where T : class =>
        All<T>(table, account, folderId, id).SingleOrDefault();
    public T[] All<T>(StateTable table, string? account = null, Guid? folderId = null, string? id = null)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"SELECT Body FROM {table} WHERE ($a IS NULL OR AccountId=$a) AND ($g IS NULL OR GameId=$g) AND ($i IS NULL OR Id=$i)";
        cmd.Parameters.AddWithValue("$a", (object?)account ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$g", (object?)folderId?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$i", (object?)id ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        List<T> items = [];
        while (reader.Read()) items.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Format.Json)!);
        return items.ToArray();
    }
    public void Set(StateTable table, string account, Guid folderId, object? value, string id = "") =>
        Batch([(table, account, folderId, value, id)]);
    public void Batch(IEnumerable<(StateTable table, string account, Guid folderId, object? value, string id)> rows)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        foreach (var (table, account, folderId, value, id) in rows)
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = value == null ? $"DELETE FROM {table} WHERE AccountId=$a AND GameId=$g AND Id=$i" :
                $"INSERT OR REPLACE INTO {table} VALUES ($a,$g,$i,$b)";
            cmd.Parameters.AddWithValue("$a", account);
            cmd.Parameters.AddWithValue("$g", folderId.ToString());
            cmd.Parameters.AddWithValue("$i", id);
            if (value != null) cmd.Parameters.AddWithValue("$b", JsonSerializer.Serialize(value, Format.Json));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
    public Binding[] Bindings(string? account = null) => All<Binding>(StateTable.Binding, account);
    public Binding Binding(string account, Guid folderId) => Get<Binding>(StateTable.Binding, account, folderId) ?? throw new InvalidOperationException("binding");
    public void Save(Binding b) => Set(StateTable.Binding, b.Account, b.FolderId, b);
    public void PruneStaging()
    {
        // Called between serialized operations only. Unfinished operations may belong to a signed-out account.
        var keep = All<Pending>(StateTable.PendingOperation).Select(x => x.Directory)
            .Concat(All<Journal>(StateTable.ApplyJournal).Select(j => Path.GetDirectoryName(j.Prepared)!)).ToHashSet();
        foreach (string kind in new[] { "inbox", "outbox" })
        {
            string parent = Path.Join(Data, kind);
            if (!Directory.Exists(parent)) continue;
            FileTree.SafeRoot(parent);
            foreach (var dir in Directory.EnumerateDirectories(parent))
            {
                if (keep.Contains(dir) || !Guid.TryParseExact(Path.GetFileName(dir), "N", out _)) continue;
                try
                {
                    FileTree.SafeRoot(dir);
                    if (FileTree.Within(dir, parent) && Path.GetDirectoryName(dir) == parent) Directory.Delete(dir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
    public void Log(Guid id, string stage)
    {
        try { File.AppendAllText(Path.Join(Data, "diagnostics.log"), $"{DateTimeOffset.UtcNow:O} {id} {stage}{Environment.NewLine}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public string Backup(Guid folderId)
    {
        var parent = Path.Join(Data, "backups", folderId.ToString());
        Directory.CreateDirectory(parent);
        FileTree.SafeRoot(parent);
        var name = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..10];
        string path = Path.Join(parent, name);
        Directory.CreateDirectory(path);
        FileTree.SafeRoot(path);
        return path;
    }
    public string NewDir(string category)
    {
        var path = Path.Combine(Data, category, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        FileTree.SafeRoot(path);
        return path;
    }
}
