using System;
using System.Data;
using System.Data.Common;
using System.IO;

namespace LocalHarness.Persistence
{
    // SQLite provider is loaded at runtime. Install System.Data.SQLite.Core before enabling this initializer.
    public sealed class DatabaseInitializer
    {
        private readonly DbProviderFactory _factory;
        private readonly string _connectionString;

        public DatabaseInitializer(DbProviderFactory factory, string databasePath)
        {
            if (factory == null) throw new ArgumentNullException("factory");
            if (String.IsNullOrWhiteSpace(databasePath)) throw new ArgumentException("Database path required.");
            _factory = factory;
            string full = Path.GetFullPath(databasePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            _connectionString = "Data Source=" + full + ";Version=3;";
        }

        public void Initialize()
        {
            using (DbConnection connection = _factory.CreateConnection())
            {
                if (connection == null) throw new InvalidOperationException("Provider did not create a connection.");
                connection.ConnectionString = _connectionString;
                connection.Open();
                using (DbCommand command = connection.CreateCommand())
                {
                    command.CommandText =
                        "CREATE TABLE IF NOT EXISTS Tasks (TaskId TEXT PRIMARY KEY, Status TEXT NOT NULL, CreatedUtc TEXT NOT NULL);" +
                        "CREATE TABLE IF NOT EXISTS ToolCalls (TaskId TEXT NOT NULL, CallId TEXT NOT NULL, ToolName TEXT NOT NULL, Status TEXT NOT NULL, ArgumentsHash TEXT, ResultJson TEXT, PRIMARY KEY(TaskId, CallId));" +
                        "CREATE TABLE IF NOT EXISTS AuditEvents (Id INTEGER PRIMARY KEY AUTOINCREMENT, TaskId TEXT, CallId TEXT, EventName TEXT NOT NULL, Detail TEXT, CreatedUtc TEXT NOT NULL);";
                    command.ExecuteNonQuery();
                }
            }
        }
    }
}