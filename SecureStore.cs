using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using System.Text.Json;

public sealed class SecureStore {
    private readonly string _connection;
    private readonly IDataProtector _protector;
    private readonly object _gate = new();

    public SecureStore(StorageLocation storage, IDataProtectionProvider protection) {
        var file = Path.Combine(storage.Directory, "tesla_service.db");
        _connection = new SqliteConnectionStringBuilder { DataSource = file }.ToString();
        _protector = protection.CreateProtector("TeslaService.SecureStore.v1");
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS vault (name TEXT PRIMARY KEY, payload TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    private SqliteConnection Open() {
        var conn = new SqliteConnection(_connection);
        conn.Open();
        return conn;
    }
    public T? Get<T>(string name) {
        lock (_gate) {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT payload FROM vault WHERE name = $name";
            cmd.Parameters.AddWithValue("$name", name);
            var cipher = cmd.ExecuteScalar() as string;
            return cipher is null ? default : JsonSerializer.Deserialize<T>(_protector.Unprotect(cipher));
        }
    }
    public void Put<T>(string name, T value) {
        lock (_gate) {
            var cipher = _protector.Protect(JsonSerializer.Serialize(value));
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO vault(name,payload) VALUES ($name,$payload) ON CONFLICT(name) DO UPDATE SET payload=excluded.payload";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$payload", cipher);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }
}
