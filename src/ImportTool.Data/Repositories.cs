using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Data.OleDb;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ImportTool.Common;

namespace ImportTool.Data
{
    public interface IMdbDataReader
    {
        SourceFileInfo GetFileInfo(string mdbFilePath);
        SourceAnalysisReport AnalyzeFile(string mdbFilePath);
        IList<MdbTableInfo> GetTables(string mdbFilePath);
        IList<ImportRecord> ReadRows(string mdbFilePath);
        IList<ImportRecord> ReadRows(string mdbFilePath, string tableName);
    }

    public interface IPostgreSqlDataService
    {
        string BuildConnectionString(PostgreSqlConnectionSettings settings);
        void TestConnection(PostgreSqlConnectionSettings settings);
        void EnsureTargetTable(PostgreSqlConnectionSettings settings, string tableName);
        IList<ImportRecord> ReadRows(PostgreSqlConnectionSettings settings, string tableName, int maxRows);
        void InsertRows(PostgreSqlConnectionSettings settings, IEnumerable<ImportRecord> rows, string sourceFilePath, string tableName);
    }

    public interface IDataMappingService
    {
        ImportRecord MapRecord(ImportRecord sourceRecord, ImportJobSettings settings);
    }

    public sealed class MdbDataReader : IMdbDataReader
    {
        public SourceFileInfo GetFileInfo(string mdbFilePath)
        {
            var rows = ReadRows(mdbFilePath);
            return new SourceFileInfo { FilePath = mdbFilePath, RecordCount = rows.Count };
        }

        public SourceAnalysisReport AnalyzeFile(string mdbFilePath)
        {
            var tables = GetTables(mdbFilePath);
            var firstTable = tables.FirstOrDefault();
            var rows = firstTable == null ? new List<ImportRecord>() : ReadRows(mdbFilePath, firstTable.TableName);

            return new SourceAnalysisReport
            {
                FilePath = mdbFilePath,
                TableNames = tables.Select(t => t.TableName).ToList(),
                RecordCount = rows.Count,
                ColumnNames = firstTable == null ? new List<string>() : firstTable.ColumnNames,
                Summary = string.Format("Tables: {0}; Records first table: {1}", tables.Count, rows.Count)
            };
        }

        public IList<MdbTableInfo> GetTables(string mdbFilePath)
        {
            var result = new List<MdbTableInfo>();
            using (var connection = new OleDbConnection(BuildAccessConnectionString(mdbFilePath)))
            {
                connection.Open();
                var tables = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, new object[] { null, null, null, "TABLE" });
                if (tables == null)
                {
                    return result;
                }

                foreach (System.Data.DataRow tableRow in tables.Rows)
                {
                    var tableName = Convert.ToString(tableRow["TABLE_NAME"]);
                    if (string.IsNullOrWhiteSpace(tableName) || tableName.StartsWith("MSys", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    result.Add(new MdbTableInfo
                    {
                        TableName = tableName,
                        ColumnNames = GetColumns(connection, tableName)
                    });
                }
            }

            return result;
        }

        public IList<ImportRecord> ReadRows(string mdbFilePath)
        {
            var table = GetTables(mdbFilePath).FirstOrDefault();
            return table == null ? new List<ImportRecord>() : ReadRows(mdbFilePath, table.TableName);
        }

        public IList<ImportRecord> ReadRows(string mdbFilePath, string tableName)
        {
            var records = new List<ImportRecord>();
            using (var connection = new OleDbConnection(BuildAccessConnectionString(mdbFilePath)))
            using (var command = new OleDbCommand(string.Format("SELECT * FROM [{0}]", tableName), connection))
            {
                connection.Open();
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var record = new ImportRecord();
                        for (var i = 0; i < reader.FieldCount; i++)
                        {
                            record.Values[reader.GetName(i)] = reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i));
                        }

                        records.Add(record);
                    }
                }
            }

            return records;
        }

        private static List<string> GetColumns(OleDbConnection connection, string tableName)
        {
            var columns = new List<string>();
            var schema = connection.GetOleDbSchemaTable(OleDbSchemaGuid.Columns, new object[] { null, null, tableName, null });
            if (schema == null)
            {
                return columns;
            }

            foreach (System.Data.DataRow row in schema.Rows)
            {
                columns.Add(Convert.ToString(row["COLUMN_NAME"]));
            }

            return columns;
        }

        private static string BuildAccessConnectionString(string mdbFilePath)
        {
            return string.Format("Provider=Microsoft.Jet.OLEDB.4.0;Data Source={0};User Id=admin;Password=;", mdbFilePath);
        }
    }

    public sealed class PostgreSqlDataService : IPostgreSqlDataService
    {
        public string BuildConnectionString(PostgreSqlConnectionSettings settings)
        {
            return settings.ToOdbcConnectionString();
        }

        public void TestConnection(PostgreSqlConnectionSettings settings)
        {
            using (var connection = new OdbcConnection(BuildConnectionString(settings)))
            {
                connection.Open();
            }
        }

        public void EnsureTargetTable(PostgreSqlConnectionSettings settings, string tableName)
        {
            using (var connection = new OdbcConnection(BuildConnectionString(settings)))
            using (var command = new OdbcCommand(
                string.Format("CREATE TABLE IF NOT EXISTS {0} (id SERIAL PRIMARY KEY, source_file TEXT, row_number INTEGER, raw_data TEXT, mapped_data TEXT, created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP)", SanitizeIdentifier(tableName)),
                connection))
            {
                connection.Open();
                command.ExecuteNonQuery();
            }
        }

        public IList<ImportRecord> ReadRows(PostgreSqlConnectionSettings settings, string tableName, int maxRows)
        {
            var rows = new List<ImportRecord>();
            using (var connection = new OdbcConnection(BuildConnectionString(settings)))
            using (var command = new OdbcCommand(string.Format("SELECT * FROM {0} LIMIT {1}", SanitizeIdentifier(tableName), Math.Max(1, maxRows)), connection))
            {
                connection.Open();
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var record = new ImportRecord();
                        for (var i = 0; i < reader.FieldCount; i++)
                        {
                            record.Values[reader.GetName(i)] = reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i));
                        }

                        rows.Add(record);
                    }
                }
            }

            return rows;
        }

        public void InsertRows(PostgreSqlConnectionSettings settings, IEnumerable<ImportRecord> rows, string sourceFilePath, string tableName)
        {
            using (var connection = new OdbcConnection(BuildConnectionString(settings)))
            {
                connection.Open();
                var index = 0;
                foreach (var row in rows)
                {
                    index++;
                    using (var command = new OdbcCommand(
                        string.Format("INSERT INTO {0} (source_file, row_number, raw_data, mapped_data) VALUES (?, ?, ?, ?)", SanitizeIdentifier(tableName)),
                        connection))
                    {
                        command.Parameters.AddWithValue("source_file", sourceFilePath);
                        command.Parameters.AddWithValue("row_number", index);
                        command.Parameters.AddWithValue("raw_data", SerializeValues(row.Values));
                        command.Parameters.AddWithValue("mapped_data", SerializeValues(row.Values));
                        command.ExecuteNonQuery();
                    }
                }
            }
        }

        private static string SerializeValues(IEnumerable<KeyValuePair<string, string>> values)
        {
            var builder = new StringBuilder();
            foreach (var value in values)
            {
                if (builder.Length > 0)
                {
                    builder.Append(";");
                }

                builder.Append(value.Key);
                builder.Append("=");
                builder.Append(value.Value);
            }

            return builder.ToString();
        }

        private static string SanitizeIdentifier(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return "imported_data";
            }

            var cleaned = Regex.Replace(input, "[^A-Za-z0-9_]", "_");
            return cleaned.Length == 0 ? "imported_data" : cleaned;
        }
    }

    public sealed class DataMappingService : IDataMappingService
    {
        public ImportRecord MapRecord(ImportRecord sourceRecord, ImportJobSettings settings)
        {
            var mapped = new ImportRecord();
            foreach (var entry in sourceRecord.Values)
            {
                var targetName = entry.Key;
                if (settings.ColumnMappings != null && settings.ColumnMappings.ContainsKey(entry.Key))
                {
                    targetName = settings.ColumnMappings[entry.Key];
                }

                mapped.Values[targetName] = entry.Value;
            }

            return mapped;
        }
    }
}
