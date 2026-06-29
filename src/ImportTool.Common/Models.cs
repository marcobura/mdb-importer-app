using System.Collections.Generic;

namespace ImportTool.Common
{
    public enum ImportProcessState
    {
        Idle,
        Running,
        Paused,
        Stopped,
        Completed,
        Faulted
    }

    public sealed class ImportJobSettings
    {
        public string SourceFilePath { get; set; }
        public List<string> SourceFiles { get; set; } = new List<string>();
        public PostgreSqlConnectionSettings PostgreSqlConnection { get; set; } = new PostgreSqlConnectionSettings();
        public string PostgreSqlConnectionString { get; set; }
        public string TargetTableName { get; set; } = "imported_data";
        public bool EncryptSensitiveData { get; set; }
        public bool ApplyRowFilter { get; set; }
        public bool TrimValues { get; set; }
        public string LogFilePath { get; set; }
        public Dictionary<string, string> ColumnMappings { get; set; } = new Dictionary<string, string>();
    }

    public sealed class PostgreSqlConnectionSettings
    {
        public string Server { get; set; } = "localhost";
        public int Port { get; set; } = 5432;
        public string UserName { get; set; } = "postgres";
        public string Password { get; set; }
        public string DatabaseName { get; set; } = "postgres";

        public string ToOdbcConnectionString()
        {
            return string.Format(
                "Driver={{PostgreSQL Unicode}};Server={0};Port={1};Database={2};Uid={3};Pwd={4};",
                Server,
                Port,
                DatabaseName,
                UserName,
                Password);
        }
    }

    public sealed class ImportRecord
    {
        public Dictionary<string, string> Values { get; set; } = new Dictionary<string, string>();
    }

    public sealed class SourceFileInfo
    {
        public string FilePath { get; set; }
        public int RecordCount { get; set; }
    }

    public sealed class SourceAnalysisReport
    {
        public string FilePath { get; set; }
        public List<string> TableNames { get; set; } = new List<string>();
        public int RecordCount { get; set; }
        public List<string> ColumnNames { get; set; } = new List<string>();
        public string Summary { get; set; }
    }

    public sealed class MdbTableInfo
    {
        public string TableName { get; set; }
        public List<string> ColumnNames { get; set; } = new List<string>();
    }

    public sealed class ImportStatistics
    {
        public ImportProcessState State { get; set; }
        public int RecordsRead { get; set; }
        public int RecordsWritten { get; set; }
        public int RecordsFiltered { get; set; }
        public int Errors { get; set; }
        public int CurrentFileIndex { get; set; }
        public int TotalFiles { get; set; }
    }

    public sealed class ImportResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public ImportStatistics Statistics { get; set; }
    }
}
