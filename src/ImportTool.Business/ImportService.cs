using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ImportTool.Common;
using ImportTool.Data;

namespace ImportTool.Business
{
    public interface IImportService
    {
        ImportStatistics GetStatistics();
        List<SourceAnalysisReport> AnalyzeSourceFiles(ImportJobSettings settings);
        ImportResult RunImport(ImportJobSettings settings);
        void Pause();
        void Resume();
        void Stop();
    }

    public sealed class ImportService : IImportService
    {
        private readonly IMdbDataReader _mdbDataReader;
        private readonly IPostgreSqlDataService _postgreSqlDataService;
        private readonly IDataMappingService _mappingService;
        private readonly object _sync = new object();
        private ImportStatistics _statistics;
        private volatile bool _stopRequested;
        private volatile bool _pauseRequested;

        public ImportService()
            : this(new MdbDataReader(), new PostgreSqlDataService(), new DataMappingService())
        {
        }

        public ImportService(IMdbDataReader mdbDataReader, IPostgreSqlDataService postgreSqlDataService, IDataMappingService mappingService)
        {
            _mdbDataReader = mdbDataReader;
            _postgreSqlDataService = postgreSqlDataService;
            _mappingService = mappingService;
            _statistics = new ImportStatistics { State = ImportProcessState.Idle };
        }

        public ImportStatistics GetStatistics()
        {
            lock (_sync)
            {
                return new ImportStatistics
                {
                    State = _statistics.State,
                    RecordsRead = _statistics.RecordsRead,
                    RecordsWritten = _statistics.RecordsWritten,
                    RecordsFiltered = _statistics.RecordsFiltered,
                    Errors = _statistics.Errors,
                    CurrentFileIndex = _statistics.CurrentFileIndex,
                    TotalFiles = _statistics.TotalFiles
                };
            }
        }

        public List<SourceAnalysisReport> AnalyzeSourceFiles(ImportJobSettings settings)
        {
            var reports = new List<SourceAnalysisReport>();
            foreach (var file in GetSourceFiles(settings))
            {
                reports.Add(_mdbDataReader.AnalyzeFile(file));
            }

            return reports;
        }

        public ImportResult RunImport(ImportJobSettings settings)
        {
            _stopRequested = false;
            _pauseRequested = false;
            var files = GetSourceFiles(settings);
            _statistics = new ImportStatistics { State = ImportProcessState.Running, TotalFiles = files.Count };

            try
            {
                Log(settings, "Import session started.");
                _postgreSqlDataService.EnsureTargetTable(settings.PostgreSqlConnection, settings.TargetTableName);

                foreach (var file in files)
                {
                    if (_stopRequested)
                    {
                        break;
                    }

                    _statistics.CurrentFileIndex = files.IndexOf(file) + 1;
                    Log(settings, string.Format("Processing source file: {0}", file));

                    var rows = _mdbDataReader.ReadRows(file);
                    _statistics.RecordsRead += rows.Count;
                    Log(settings, string.Format("Read {0} rows from {1}", rows.Count, file));

                    var mappedRows = new List<ImportRecord>();
                    foreach (var row in rows)
                    {
                        if (_stopRequested)
                        {
                            break;
                        }

                        while (_pauseRequested)
                        {
                            Thread.Sleep(200);
                            if (_stopRequested)
                            {
                                break;
                            }
                        }

                        mappedRows.Add(_mappingService.MapRecord(row, settings));
                    }

                    if (_stopRequested)
                    {
                        break;
                    }

                    _postgreSqlDataService.InsertRows(settings.PostgreSqlConnection, mappedRows, file, settings.TargetTableName);
                    _statistics.RecordsWritten += mappedRows.Count;
                    Log(settings, string.Format("Inserted {0} rows into target table {1}", mappedRows.Count, settings.TargetTableName));
                }

                _statistics.State = _stopRequested ? ImportProcessState.Stopped : ImportProcessState.Completed;
                return new ImportResult
                {
                    Success = true,
                    Message = "Import completed successfully.",
                    Statistics = GetStatistics()
                };
            }
            catch (Exception ex)
            {
                _statistics.State = ImportProcessState.Faulted;
                _statistics.Errors++;
                Log(settings, string.Format("ERROR: {0}", ex.Message));
                return new ImportResult
                {
                    Success = false,
                    Message = ex.Message,
                    Statistics = GetStatistics()
                };
            }
        }

        public void Pause()
        {
            _pauseRequested = true;
            lock (_sync)
            {
                _statistics.State = ImportProcessState.Paused;
            }
        }

        public void Resume()
        {
            _pauseRequested = false;
            lock (_sync)
            {
                _statistics.State = ImportProcessState.Running;
            }
        }

        public void Stop()
        {
            _stopRequested = true;
            lock (_sync)
            {
                _statistics.State = ImportProcessState.Stopped;
            }
        }

        private static List<string> GetSourceFiles(ImportJobSettings settings)
        {
            if (settings.SourceFiles != null && settings.SourceFiles.Any())
            {
                return settings.SourceFiles.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
            }

            if (!string.IsNullOrWhiteSpace(settings.SourceFilePath))
            {
                return new List<string> { settings.SourceFilePath };
            }

            return new List<string>();
        }

        private static void Log(ImportJobSettings settings, string message)
        {
            if (string.IsNullOrWhiteSpace(settings.LogFilePath))
            {
                return;
            }

            var entry = string.Format("{0} {1}{2}", DateTime.Now, message, Environment.NewLine);
            File.AppendAllText(settings.LogFilePath, entry);
        }
    }
}
