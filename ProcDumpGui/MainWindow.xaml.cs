using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace ProcDumpGui
{
    public partial class MainWindow : Window
    {
        private readonly ObservableCollection<ProcessInfo> _allProcesses = new ObservableCollection<ProcessInfo>();
        private readonly ObservableCollection<ProcessInfo> _visibleProcesses = new ObservableCollection<ProcessInfo>();
        private Process _runningProcDump;
        private bool _isInitialized;

        public MainWindow()
        {
            InitializeComponent();
            _isInitialized = true;
            ProcessGrid.ItemsSource = _visibleProcesses;
            ProcDumpPathTextBox.Text = GetDefaultProcDumpPath();
            DumpFolderTextBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Dumps");
            FilePrefixTextBox.Text = "memorydump";
            RefreshProcesses();
            UpdateModeState();
            UpdateCommandPreview();
        }

        private void RefreshProcesses_Click(object sender, RoutedEventArgs e)
        {
            RefreshProcesses();
        }

        private void ProcessFilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyProcessFilter();
        }

        private void ProcessGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized)
            {
                return;
            }

            var selected = ProcessGrid.SelectedItem as ProcessInfo;
            if (selected != null)
            {
                FilePrefixTextBox.Text = MakeSafeFileName(selected.Name);
            }

            UpdateCommandPreview();
        }

        private void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized)
            {
                return;
            }

            UpdateModeState();
            UpdateCommandPreview();
        }

        private void AnyOption_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitialized)
            {
                UpdateCommandPreview();
            }
        }

        private void AnyOption_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized)
            {
                return;
            }

            UpdateCommandPreview();
        }

        private void BrowseProcDump_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "ProcDump|procdump64.exe;procdump.exe|可执行文件|*.exe|所有文件|*.*",
                Title = "选择 ProcDump 程序"
            };

            if (dialog.ShowDialog(this) == true)
            {
                ProcDumpPathTextBox.Text = dialog.FileName;
                UpdateCommandPreview();
            }
        }

        private void BrowseDumpFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择 dump 输出目录";
                dialog.SelectedPath = DumpFolderTextBox.Text;

                if (dialog.ShowDialog() == Forms.DialogResult.OK)
                {
                    DumpFolderTextBox.Text = dialog.SelectedPath;
                    UpdateCommandPreview();
                }
            }
        }

        private void BrowseAnalyzeDump_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Dump 文件|*.dmp|所有文件|*.*",
                Title = "选择要分析的 dump 文件"
            };

            if (dialog.ShowDialog(this) == true)
            {
                AnalyzeDumpPathTextBox.Text = dialog.FileName;
            }
        }

        private async void AnalyzeDump_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dumpFile = AnalyzeDumpPathTextBox.Text.Trim();
                if (string.IsNullOrWhiteSpace(dumpFile) || !File.Exists(dumpFile))
                {
                    throw new InvalidOperationException("请先选择有效的 dump 文件。");
                }

                var topCount = ReadPositiveInt(AnalyzeTopTextBox, "Top数量");

                AnalyzeButton.IsEnabled = false;
                AnalyzeResultGrid.ItemsSource = null;
                AnalyzeSummaryTextBox.Text = string.Empty;
                AnalyzeLogTextBox.Clear();
                AppendAnalyzeLog("开始分析：" + dumpFile);
                StatusTextBlock.Text = "正在分析 Dump...";

                var result = await System.Threading.Tasks.Task.Run(() => DumpAnalyzer.AnalyzeManagedHeap(dumpFile, topCount));

                AnalyzeResultGrid.ItemsSource = result.Types;
                AnalyzeSummaryTextBox.Text = string.Format(
                    "CLR: {0}    对象数: {1:N0}    托管堆大小: {2:N2} MB    显示Top: {3}",
                    result.ClrVersion,
                    result.ObjectCount,
                    result.TotalBytes / 1024d / 1024d,
                    result.Types.Count);

                AppendAnalyzeLog("分析完成。");
                AppendAnalyzeLog("提示：优先关注总大小高、数量持续增长、或业务类型/ViewModel/Bitmap/byte[]/string 等类型。");
                StatusTextBlock.Text = "Dump 分析完成";
            }
            catch (Exception ex)
            {
                AppendAnalyzeLog("错误：" + ex.Message);
                StatusTextBlock.Text = "Dump 分析失败";
            }
            finally
            {
                AnalyzeButton.IsEnabled = true;
            }
        }

        private async void Run_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var command = BuildCommand();
                Directory.CreateDirectory(command.DumpFolder);

                LogTextBox.Clear();
                AppendLog("开始执行：");
                AppendLog(command.Executable + " " + command.Arguments);

                SetRunningState(true);

                var startInfo = new ProcessStartInfo
                {
                    FileName = command.Executable,
                    Arguments = command.Arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = command.DumpFolder
                };

                _runningProcDump = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
                _runningProcDump.OutputDataReceived += (s, args) => AppendLogFromWorker(args.Data);
                _runningProcDump.ErrorDataReceived += (s, args) => AppendLogFromWorker(args.Data);

                _runningProcDump.Start();
                _runningProcDump.BeginOutputReadLine();
                _runningProcDump.BeginErrorReadLine();

                await System.Threading.Tasks.Task.Run(() => _runningProcDump.WaitForExit());

                AppendLog("退出代码：" + _runningProcDump.ExitCode);
                StatusTextBlock.Text = _runningProcDump.ExitCode == 0 ? "完成" : "已结束，请查看日志";
            }
            catch (Exception ex)
            {
                AppendLog("错误：" + ex.Message);
                StatusTextBlock.Text = "执行失败";
            }
            finally
            {
                if (_runningProcDump != null)
                {
                    _runningProcDump.Dispose();
                    _runningProcDump = null;
                }

                SetRunningState(false);
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_runningProcDump != null && !_runningProcDump.HasExited)
                {
                    _runningProcDump.Kill();
                    AppendLog("已取消。");
                    StatusTextBlock.Text = "已取消";
                }
            }
            catch (Exception ex)
            {
                AppendLog("取消失败：" + ex.Message);
            }
        }

        private void OpenDumpFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = DumpFolderTextBox.Text.Trim();
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                Process.Start("explorer.exe", folder);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "打开目录失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void RefreshProcesses()
        {
            _allProcesses.Clear();

            foreach (var process in Process.GetProcesses().OrderBy(p => p.ProcessName))
            {
                try
                {
                    _allProcesses.Add(new ProcessInfo
                    {
                        Id = process.Id,
                        Name = process.ProcessName,
                        WorkingSetMb = Math.Round(process.WorkingSet64 / 1024d / 1024d, 1)
                    });
                }
                catch
                {
                    // Some system processes can disappear or deny access while enumerating.
                }
                finally
                {
                    process.Dispose();
                }
            }

            ApplyProcessFilter();
            StatusTextBlock.Text = "已刷新进程：" + _allProcesses.Count;
        }

        private void ApplyProcessFilter()
        {
            var filter = (ProcessFilterTextBox.Text ?? string.Empty).Trim();
            var selectedId = (ProcessGrid.SelectedItem as ProcessInfo)?.Id;

            _visibleProcesses.Clear();

            IEnumerable<ProcessInfo> query = _allProcesses;
            if (!string.IsNullOrWhiteSpace(filter))
            {
                query = query.Where(p =>
                    p.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Id.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            foreach (var process in query)
            {
                _visibleProcesses.Add(process);
            }

            if (selectedId.HasValue)
            {
                ProcessGrid.SelectedItem = _visibleProcesses.FirstOrDefault(p => p.Id == selectedId.Value);
            }
        }

        private ProcDumpCommand BuildCommand()
        {
            var procDumpPath = ProcDumpPathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(procDumpPath) || !File.Exists(procDumpPath))
            {
                throw new InvalidOperationException("请先选择有效的 ProcDump 程序，或把 procdump64.exe 放到程序运行目录下的 Procdump 文件夹中。");
            }

            var selected = ProcessGrid.SelectedItem as ProcessInfo;
            if (selected == null)
            {
                throw new InvalidOperationException("请先选择目标进程。");
            }

            var dumpFolder = DumpFolderTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(dumpFolder))
            {
                throw new InvalidOperationException("请填写 Dump 输出目录。");
            }

            var args = new List<string>();
            if (AcceptEulaCheckBox.IsChecked == true)
            {
                args.Add("-accepteula");
            }

            args.Add("-ma");

            if (GetModeTag() == "Memory")
            {
                args.Add("-m");
                args.Add(ReadPositiveInt(MemoryThresholdTextBox, "内存阈值").ToString());
                args.Add("-n");
                args.Add(ReadPositiveInt(DumpCountTextBox, "抓取次数").ToString());
                args.Add("-s");
                args.Add(ReadPositiveInt(IntervalSecondsTextBox, "间隔秒数").ToString());
            }

            args.Add(selected.Id.ToString());
            args.Add(Quote(BuildDumpFilePath(dumpFolder, selected)));

            return new ProcDumpCommand
            {
                Executable = procDumpPath,
                Arguments = string.Join(" ", args),
                DumpFolder = dumpFolder
            };
        }

        private string BuildDumpFilePath(string dumpFolder, ProcessInfo selected)
        {
            var prefix = MakeSafeFileName(FilePrefixTextBox.Text);
            if (string.IsNullOrWhiteSpace(prefix))
            {
                prefix = MakeSafeFileName(selected.Name);
            }

            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var mode = GetModeTag() == "Memory" ? "threshold" : "full";
            return Path.Combine(dumpFolder, prefix + "_" + selected.Id + "_" + mode + "_" + stamp + ".dmp");
        }

        private void UpdateModeState()
        {
            if (MemoryThresholdTextBox == null || DumpCountTextBox == null || IntervalSecondsTextBox == null)
            {
                return;
            }

            var isMemoryMode = GetModeTag() == "Memory";
            MemoryThresholdTextBox.IsEnabled = isMemoryMode;
            DumpCountTextBox.IsEnabled = isMemoryMode;
            IntervalSecondsTextBox.IsEnabled = isMemoryMode;
        }

        private void UpdateCommandPreview()
        {
            try
            {
                var command = BuildCommand();
                CommandPreviewTextBox.Text = command.Executable + " " + command.Arguments;
            }
            catch
            {
                CommandPreviewTextBox.Text = "请选择 ProcDump 程序和目标进程后显示命令。";
            }
        }

        private string GetModeTag()
        {
            var item = ModeComboBox.SelectedItem as ComboBoxItem;
            return item == null ? "Now" : Convert.ToString(item.Tag);
        }

        private int ReadPositiveInt(TextBox textBox, string name)
        {
            int value;
            if (!int.TryParse(textBox.Text.Trim(), out value) || value <= 0)
            {
                throw new InvalidOperationException(name + "必须是大于 0 的整数。");
            }

            return value;
        }

        private void SetRunningState(bool isRunning)
        {
            RunButton.IsEnabled = !isRunning;
            CancelButton.IsEnabled = isRunning;
            ProcessGrid.IsEnabled = !isRunning;
            StatusTextBlock.Text = isRunning ? "正在执行 ProcDump..." : StatusTextBlock.Text;
        }

        private void AppendLogFromWorker(string text)
        {
            if (text == null)
            {
                return;
            }

            Dispatcher.Invoke(() => AppendLog(text));
        }

        private void AppendLog(string text)
        {
            LogTextBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
            LogTextBox.ScrollToEnd();
        }

        private void AppendAnalyzeLog(string text)
        {
            AnalyzeLogTextBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
            AnalyzeLogTextBox.ScrollToEnd();
        }

        private static string MakeSafeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(value.Trim().Length);
            foreach (var ch in value.Trim())
            {
                builder.Append(invalid.Contains(ch) ? '_' : ch);
            }

            return builder.ToString();
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string GetDefaultProcDumpPath()
        {
            var baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            var procdumpFolder = Path.Combine(baseDirectory, "Procdump");
            var preferredName = Environment.Is64BitOperatingSystem ? "procdump64.exe" : "procdump.exe";
            var fallbackName = Environment.Is64BitOperatingSystem ? "procdump.exe" : "procdump64.exe";

            var preferredPath = Path.Combine(procdumpFolder, preferredName);
            if (File.Exists(preferredPath))
            {
                return preferredPath;
            }

            var fallbackPath = Path.Combine(procdumpFolder, fallbackName);
            if (File.Exists(fallbackPath))
            {
                return fallbackPath;
            }

            return preferredPath;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_runningProcDump != null && !_runningProcDump.HasExited)
            {
                var result = MessageBox.Show(this, "ProcDump 仍在运行，是否停止并退出？", "确认退出", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                _runningProcDump.Kill();
            }

            base.OnClosing(e);
        }
    }

    public class ProcessInfo
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public double WorkingSetMb { get; set; }
    }

    public class ProcDumpCommand
    {
        public string Executable { get; set; }
        public string Arguments { get; set; }
        public string DumpFolder { get; set; }
    }
}
