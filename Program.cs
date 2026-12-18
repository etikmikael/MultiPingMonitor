using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

ApplicationConfiguration.Initialize();
Application.Run(new MonitorWindow());

public sealed class Config
{
    public List<string> Hosts { get; set; } = new();
    public string LogMode { get; set; } = "Missade";
    public int Interval { get; set; } = 1000;
    public int Timeout { get; set; } = 900;
    public int Threshold { get; set; } = 3;
}
public sealed class HostInfo
{
    public required string Name { get; init; }
    public long Sent, Lost, Good, Sum, Min = long.MaxValue, Max;
    public long? Latest;
    public int FailStreak;
    public DateTime? FirstFailure, OutageStart, LastOutage;
    public TimeSpan TotalDowntime = TimeSpan.Zero;
    public string Status = "Väntar";
}
public sealed class MonitorWindow : Form
{
    readonly string baseDir = AppContext.BaseDirectory;
    readonly ConcurrentDictionary<string,HostInfo> hosts = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim fileLock = new(1,1);
    readonly TextBox paste = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 240, Height = 110 };
    readonly ComboBox mode = new() { Width = 105, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly NumericUpDown interval = new() { Minimum = 250, Maximum = 60000, Increment = 250, Value = 1000, Width = 75 };
    readonly NumericUpDown timeout = new() { Minimum = 100, Maximum = 60000, Increment = 100, Value = 900, Width = 75 };
    readonly NumericUpDown threshold = new() { Minimum = 1, Maximum = 30, Value = 3, Width = 50 };
    readonly DataGridView grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, Text = "Redo" };
    readonly Button start = new() { Text = "Starta", Width = 85 };
    readonly Button stop = new() { Text = "Stoppa", Width = 85, Enabled = false };
    readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 500 };
    CancellationTokenSource? running;
    Config config = new();
    public MonitorWindow()
    {
        Text = "MultiPingMonitor 0.1.2"; Width = 1150; Height = 650; MinimumSize = new System.Drawing.Size(800,450);
        var bar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 185, ColumnCount = 1, RowCount = 2, Padding = new Padding(8) };
        bar.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
        bar.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        var importRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var settingsRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        var add = new Button { Text = "Klistra in lista", Width = 110 };
        var import = new Button { Text = "Importera TXT", Width = 110 };
        var clear = new Button { Text = "Rensa", Width = 75 };
        var open = new Button { Text = "Öppna loggar", Width = 110 };
        mode.Items.AddRange(new object[] { "Alla", "Missade", "Ingen" }); mode.SelectedIndex = 1;
        importRow.Controls.AddRange(new Control[] { paste, add, import, clear, open });
        settingsRow.Controls.AddRange(new Control[] { new Label { Text = "Loggning", AutoSize = true, Padding = new Padding(0,7,0,0) }, mode, new Label { Text = "Intervall ms", AutoSize = true, Padding = new Padding(0,7,0,0) }, interval, new Label { Text = "Timeout ms", AutoSize = true, Padding = new Padding(0,7,0,0) }, timeout, new Label { Text = "Avbrott efter missar", AutoSize = true, Padding = new Padding(0,7,0,0) }, threshold, start, stop });
        bar.Controls.Add(importRow, 0, 0); bar.Controls.Add(settingsRow, 0, 1);
        foreach (string c in new[] { "Host", "Status", "Senaste ms", "Skickade", "Missade", "Förlust %", "Min ms", "Max ms", "Medel ms", "Avbrott sedan", "Senaste avbrott", "Total nedtid" }) grid.Columns.Add("c" + grid.Columns.Count, c);
        Controls.Add(grid); Controls.Add(status); Controls.Add(bar);
        LoadConfig();
        add.Click += (_,_) => AddHosts(paste.Text);
        import.Click += (_,_) => { using var d = new OpenFileDialog { Filter = "Textfiler|*.txt|Alla filer|*.*" }; if (d.ShowDialog() == DialogResult.OK) { try { AddHosts(File.ReadAllText(d.FileName)); } catch (Exception ex) { MessageBox.Show(ex.Message); } } };
        clear.Click += (_,_) => { if (running is null) { hosts.Clear(); SaveConfig(); Render(); } };
        open.Click += (_,_) => { Directory.CreateDirectory(Path.Combine(baseDir,"Logs")); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = Path.Combine(baseDir,"Logs"), UseShellExecute = true }); };
        start.Click += (_,_) => Start(); stop.Click += (_,_) => Stop();
        mode.SelectedIndexChanged += (_,_) => SaveConfig(); interval.ValueChanged += (_,_) => SaveConfig(); timeout.ValueChanged += (_,_) => SaveConfig(); threshold.ValueChanged += (_,_) => SaveConfig();
        uiTimer.Tick += (_,_) => Render(); uiTimer.Start();
        FormClosing += (_,_) => { running?.Cancel(); SaveConfig(); };
        Render();
    }
    void LoadConfig()
    {
        try { var path = Path.Combine(baseDir,"config.json"); if (File.Exists(path)) config = JsonSerializer.Deserialize<Config>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) { status.Text = "Konfigurationsfel: " + ex.Message; }
        interval.Value = Math.Clamp(config.Interval,250,60000); timeout.Value = Math.Clamp(config.Timeout,100,60000); threshold.Value = Math.Clamp(config.Threshold,1,30);
        mode.SelectedItem = mode.Items.Contains(config.LogMode) ? config.LogMode : "Missade";
        foreach (var h in config.Hosts) hosts.TryAdd(h,new HostInfo { Name = h });
    }
    void SaveConfig()
    {
        config.Hosts = hosts.Keys.OrderBy(x => x).ToList(); config.Interval = (int)interval.Value; config.Timeout = (int)timeout.Value;
        config.Threshold = (int)threshold.Value; config.LogMode = mode.SelectedItem?.ToString() ?? "Missade";
        try { File.WriteAllText(Path.Combine(baseDir,"config.json"),JsonSerializer.Serialize(config,new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { status.Text = "Kan inte spara: " + ex.Message; }
    }
    void AddHosts(string text)
    {
        int count = 0;
        foreach (var host in text.Split(new[] {'\r','\n','\t',';',','},StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (host.Length > 253 || host.Any(char.IsWhiteSpace) || host.Contains('/') || host.Contains('\\')) continue;
            if (hosts.TryAdd(host,new HostInfo { Name = host })) { count++; if (running is not null) _ = Monitor(hosts[host],running.Token); }
        }
        paste.Clear(); SaveConfig(); Render(); status.Text = $"Lade till {count} hostar";
    }
    void Start()
    {
        if (running is not null || hosts.IsEmpty) return;
        try { Directory.CreateDirectory(Path.Combine(baseDir,"Logs")); }
        catch (Exception ex) { MessageBox.Show("Kan inte skapa loggmapp: " + ex.Message); return; }
        SaveConfig(); running = new CancellationTokenSource(); start.Enabled = false; stop.Enabled = true;
        interval.Enabled = false; timeout.Enabled = false; threshold.Enabled = false;
        foreach (var host in hosts.Values) _ = Monitor(host,running.Token);
    }
    void Stop()
    {
        running?.Cancel(); running = null; start.Enabled = true; stop.Enabled = false;
        interval.Enabled = true; timeout.Enabled = true; threshold.Enabled = true;
    }
    async Task Monitor(HostInfo host,CancellationToken ct)
    {
        using var ping = new Ping();
        while (!ct.IsCancellationRequested)
        {
            DateTime now = DateTime.Now; bool ok = false; long ms = 0; string detail = "Timeout";
            try
            {
                var result = await ping.SendPingAsync(host.Name,TimeSpan.FromMilliseconds(config.Timeout),Array.Empty<byte>(),new PingOptions(),ct);
                ok = result.Status == IPStatus.Success; detail = result.Status.ToString(); if (ok) ms = result.RoundtripTime;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { detail = ex.GetType().Name; }
            host.Sent++;
            if (ok)
            {
                host.Good++; host.Sum += ms; host.Min = Math.Min(host.Min,ms); host.Max = Math.Max(host.Max,ms); host.Latest = ms; host.Status = "Online";
                if (host.OutageStart is DateTime outage)
                {
                    await Log("avbrott.csv","Host,Start,Slut,LängdSekunder",Csv(host.Name,outage.ToString("O"),now.ToString("O"),(now-outage).TotalSeconds.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)));
                    host.TotalDowntime += now - outage;
                    host.LastOutage = outage;
                    host.OutageStart = null;
                }
                host.FailStreak = 0; host.FirstFailure = null;
            }
            else
            {
                host.Lost++; host.Latest = null; host.FailStreak++; host.FirstFailure ??= now;
                if (host.FailStreak >= config.Threshold) host.OutageStart ??= host.FirstFailure;
                host.Status = host.OutageStart is null ? "Missad ping" : "Offline";
            }
            if (config.LogMode == "Alla" || config.LogMode == "Missade" && !ok)
                {
                var line = Csv(now.ToString("O"),host.Name,ok ? "OK" : "MISS",ok ? ms.ToString() : "",detail);
                await Log("ping.csv","Tid,Host,Status,SvarstidMs,Detalj",line);
                await Log(Path.Combine("Hosts",SafeHostFile(host.Name) + ".csv"),"Tid,Host,Status,SvarstidMs,Detalj",line);
            }
            try { await Task.Delay(Math.Max(0,config.Interval - (int)(DateTime.Now-now).TotalMilliseconds),ct); }
            catch (OperationCanceledException) { break; }
        }
    }
    static string SafeHostFile(string host)
    {
        // Stable fixed-length name, safe even for long DNS names.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(host)));
    }
    static string Csv(params string[] v) => string.Join(",",v.Select(x => "\"" + x.Replace("\"","\"\"") + "\""));
    async Task Log(string name,string header,string line)
    {
        await fileLock.WaitAsync();
        try
        {
            var path = Path.Combine(baseDir,"Logs",name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.AppendAllTextAsync(path,(!File.Exists(path) || new FileInfo(path).Length == 0 ? header + Environment.NewLine : "") + line + Environment.NewLine,Encoding.UTF8);
        }
        catch (Exception ex) { try { BeginInvoke(() => status.Text = "Loggfel: " + ex.Message); } catch { } }
        finally { fileLock.Release(); }
    }
    void Render()
    {
        grid.Rows.Clear();
        foreach (var h in hosts.Values.OrderBy(h => h.Name))
        {
            int i = grid.Rows.Add(h.Name,h.Status,h.Latest?.ToString() ?? "-",h.Sent,h.Lost,h.Sent == 0 ? "0" : (100.0*h.Lost/h.Sent).ToString("F2"),h.Good == 0 ? "-" : h.Min.ToString(),h.Good == 0 ? "-" : h.Max.ToString(),h.Good == 0 ? "-" : ((double)h.Sum/h.Good).ToString("F1"),h.OutageStart?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-",h.LastOutage?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-",(h.TotalDowntime + (h.OutageStart is DateTime since ? DateTime.Now - since : TimeSpan.Zero)).ToString(@"dd\.hh\:mm\:ss"));
            grid.Rows[i].DefaultCellStyle.BackColor = h.Status == "Offline" ? System.Drawing.Color.MistyRose : h.Status == "Missad ping" ? System.Drawing.Color.LightYellow : System.Drawing.Color.Honeydew;
        }
        if (!status.Text.StartsWith("Loggfel") && !status.Text.StartsWith("Kan inte")) status.Text = $"{hosts.Count} hostar | {hosts.Values.Count(x => x.Status == "Online")} online | {hosts.Values.Count(x => x.Status == "Offline")} offline | {(running is null ? "Stoppad" : "Övervakar")}";
    }
}
