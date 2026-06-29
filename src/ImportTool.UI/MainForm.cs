using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using ImportTool.Business;
using ImportTool.Common;

namespace ImportTool.UI
{
    public partial class MainForm : Form
    {
        private readonly IImportService _importService;
        private readonly List<string> _selectedSourceFiles = new List<string>();
        private Thread _workerThread;
        private bool _paused;

        public MainForm()
        {
            InitializeComponent();
            _importService = new ImportService();
            timer1.Interval = 1000;
            timer1.Start();
        }

        private void btnSelectSource_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Filter = "MDB files (*.mdb)|*.mdb|All files (*.*)|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _selectedSourceFiles.Clear();
                    _selectedSourceFiles.AddRange(dialog.FileNames);
                    txtSourceFile.Text = string.Join("; ", _selectedSourceFiles);
                    lstFiles.Items.Clear();
                    foreach (var file in _selectedSourceFiles)
                    {
                        lstFiles.Items.Add(file);
                    }
                }
            }
        }

        private void btnAnalyze_Click(object sender, EventArgs e)
        {
            var settings = CreateSettings();
            var reports = _importService.AnalyzeSourceFiles(settings);
            var builder = new StringBuilder();
            foreach (var report in reports)
            {
                builder.AppendLine(string.Format("File: {0}", report.FilePath));
                builder.AppendLine(string.Format("Tables: {0}", string.Join(", ", report.TableNames)));
                builder.AppendLine(string.Format("Records: {0}", report.RecordCount));
                builder.AppendLine(string.Format("Columns: {0}", string.Join(", ", report.ColumnNames)));
                builder.AppendLine("---");
            }

            txtReport.Text = builder.ToString();
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (_selectedSourceFiles.Count == 0 && string.IsNullOrWhiteSpace(txtSourceFile.Text))
            {
                MessageBox.Show(this, "Select at least one MDB source file first.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var settings = CreateSettings();
            _workerThread = new Thread(() =>
            {
                var result = _importService.RunImport(settings);
                ShowImportResult(result);
            });

            _workerThread.IsBackground = true;
            _workerThread.Start();
            btnStart.Enabled = false;
            btnPause.Enabled = true;
            btnStop.Enabled = true;
        }

        private void btnPause_Click(object sender, EventArgs e)
        {
            if (_paused)
            {
                _importService.Resume();
                _paused = false;
                btnPause.Text = "Pausa";
                return;
            }

            _importService.Pause();
            _paused = true;
            btnPause.Text = "Riprendi";
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            _importService.Stop();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            var stats = _importService.GetStatistics();
            lblState.Text = stats.State.ToString();
            lblRead.Text = string.Format("Letti: {0}", stats.RecordsRead);
            lblWritten.Text = string.Format("Scritti: {0}", stats.RecordsWritten);
            lblFiltered.Text = string.Format("Filtrati: {0}", stats.RecordsFiltered);
            lblErrors.Text = string.Format("Errori: {0}", stats.Errors);
        }

        private ImportJobSettings CreateSettings()
        {
            if (_selectedSourceFiles.Count == 0 && !string.IsNullOrWhiteSpace(txtSourceFile.Text))
            {
                _selectedSourceFiles.Add(txtSourceFile.Text);
            }

            return new ImportJobSettings
            {
                SourceFilePath = _selectedSourceFiles.Count > 0 ? _selectedSourceFiles[0] : txtSourceFile.Text,
                SourceFiles = new List<string>(_selectedSourceFiles),
                PostgreSqlConnection = CreatePostgreSqlConnectionSettings(),
                TargetTableName = txtTargetTable.Text,
                LogFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "import-log.txt"),
                ColumnMappings = ParseColumnMappings(txtMapping.Text)
            };
        }

        private PostgreSqlConnectionSettings CreatePostgreSqlConnectionSettings()
        {
            return new PostgreSqlConnectionSettings
            {
                Server = txtServer.Text,
                Port = Convert.ToInt32(numPort.Value),
                UserName = txtUser.Text,
                Password = txtPassword.Text,
                DatabaseName = txtDatabase.Text
            };
        }

        private static Dictionary<string, string> ParseColumnMappings(string input)
        {
            var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(input))
            {
                return mappings;
            }

            foreach (var item in input.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = item.Split(new[] { '=' }, 2);
                if (parts.Length == 2)
                {
                    mappings[parts[0].Trim()] = parts[1].Trim();
                }
            }

            return mappings;
        }

        private void ShowImportResult(ImportResult result)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ShowImportResult(result)));
                return;
            }

            MessageBox.Show(this, result.Message, "Import result", MessageBoxButtons.OK, result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            btnStart.Enabled = true;
            btnPause.Enabled = true;
            btnPause.Text = "Pausa";
            _paused = false;
        }
    }
}
