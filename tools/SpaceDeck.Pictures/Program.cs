// Pictures of SpaceDeck without looking at its screens: starts the app's real view models and views with made-up readings,
// draws them off screen and saves PNG files, with a report of binding errors, missing resources, exceptions and text that is
// cut off or overlaps. Run it with tools\Make-Pictures.ps1.
//
// What it stays away from: the real settings (its own folder under %TEMP%), the running SpaceDeck (no instance name, tray
// icon, hotkey, sidebar or window is ever made), the collector (its own pipe name, answered by this process), FanControl (a
// made-up folder with an empty FanControl.exe) and every device. No window is shown: the views stand in a hidden one.
// It only reads what the app's own pages read: installed memory, connected monitors, whether FanControl and the service run.
//
// One file on purpose: the same one builds against 0.2.3 (Make-Pictures.ps1 -Tag v0.2.3), to compare the classic look. What
// 0.2.3 doesn't have, and so stands under NEW_LOOK here: the look switch (SkinManager.Apply has one argument there), the new
// menu's pages and tabs, StatusLineService, ReadingStates, SensorStore.IsSettling ("Waiting", "Not found"), the cooler
// restart (message, view model and panel), SensorLimitWindow, TileSpec.HardwareName, the notice on the cooler screen, the learned lowest
// of a bar, the ready-made cooler displays, and History over days with its marks. The situation "full" is for the new look alone, and so are
// "devices" and "devicestrouble": the dashboard "All devices", which came after 0.3.0 (DEVICE_CARDS).
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpaceDeck.App;
#if NEW_LOOK
using SpaceDeck.App.Controls;
#endif
using SpaceDeck.App.Services;
using SpaceDeck.App.Themes;
using SpaceDeck.App.ViewModels;
using SpaceDeck.App.Views;
using SpaceDeck.Core.Alerts;
using SpaceDeck.Core.Automation;
using SpaceDeck.Core.Calculated;
using SpaceDeck.Core.Customization;
using SpaceDeck.Core.Dashboards;
using SpaceDeck.Core.Formatting;
using SpaceDeck.Core.Model;
using SpaceDeck.Core.Protocol;
using SpaceDeck.Core.Screens;
#if NEW_LOOK
using SpaceDeck.Core.History;
using SpaceDeck.Core.Readings;
using SpaceDeck.Core.Screens.Art;
#endif

namespace SpaceDeck.Pictures;

internal static class Program
{
#if NEW_LOOK
    private static readonly string[] Looks = ["new", "classic"];
#else
    private static readonly string[] Looks = ["classic"];
#endif
    private static readonly string[] Situations = ["calm", "trouble", "cooler", "full", "stopped", "gone", "starting"
#if DEVICE_CARDS
        , "devices", "devicestrouble"
#endif
    ];

    /// <summary>What only the new look has.</summary>
    private static readonly string[] NewOnly = ["full", "devices", "devicestrouble"];

    /// <summary>A job that takes longer hangs; its pictures so far and its report stay.</summary>
    private static readonly TimeSpan JobLimit = TimeSpan.FromMinutes(15);

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args is ["--compare", var first, var second])
        {
            return Compare.Folders(first, second);
        }

        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
        string[] List(string name) => (Option(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (Option("--out") is not { } output)
        {
            Console.WriteLine("Use tools\\Make-Pictures.ps1, or: SpaceDeck.Pictures --out FOLDER [--jobs new-calm,classic-calm] [--only text,text] [--parallel 3]\n"
                + "Another PC than the made-up one: [--pc hardware-report.json] [--cooler] (a Lian Li cooler with a screen added); jobs new-report and classic-report.\n"
                + "SpaceDeck.Pictures --compare FOLDER FOLDER");
            return 2;
        }

        output = Path.GetFullPath(output);
        if (Option("--pc") is { } report)
        {
            ReportPc.Load(Path.GetFullPath(report), withCooler: args.Contains("--cooler"));
        }

        if (Option("--job") is { } job && Option("--work") is { } work)
        {
            return Job.Run(job, output, work, List("--only"));
        }

        return RunAll(output, List("--jobs"), List("--only"), int.TryParse(Option("--parallel"), out var n) ? Math.Clamp(n, 1, 8) : 3);
    }

    /// <summary>One process per look and situation: a crash or a hang costs that one alone, and nothing carries over.</summary>
    private static int RunAll(string output, string[] wanted, string[] only, int parallel)
    {
        var watch = Stopwatch.StartNew();
        var all = ReportPc.IsOn ? [.. Looks.Select(l => $"{l}-{ReportPc.Situation}")] : Looks.SelectMany(l => Situations.Where(s => l == "new" || !NewOnly.Contains(s)).Select(s => $"{l}-{s}")).ToList();
        if (wanted.Except(all).ToList() is { Count: > 0 } unknown)
        {
            Console.WriteLine($"No such job: {string.Join(", ", unknown)}. There are: {string.Join(", ", all)}");
            return 2;
        }

        var jobs = all.Where(j => wanted.Length == 0 || wanted.Contains(j)).ToList();
        Directory.CreateDirectory(output);
        var temp = Path.Combine(Path.GetTempPath(), "SpaceDeck.Pictures." + Guid.NewGuid().ToString("N"));
        var failures = new ConcurrentBag<string>();
        try
        {
            // One at a time, the longest first: handed out in chunks, a short job would wait behind a long one while a place is free.
            Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = parallel }, job =>
            {
                try
                {
                    if (Start(job, output, Path.Combine(temp, job), only) is { } problem)
                    {
                        failures.Add($"{job}: {problem}");
                    }
                }
                catch (Exception ex)
                {
                    failures.Add($"{job}: {ex.Message}");
                }
            });
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Left behind: {temp} ({ex.Message})");
            }
        }

        var report = Path.Combine(output, "report.txt");
        var (pictures, problems) = Report.Combine(output, all, report, [.. failures.Order(StringComparer.Ordinal)], watch.Elapsed);
        Console.WriteLine($"\n{pictures} pictures, {problems} different problems, {watch.Elapsed:m\\:ss} minutes.\nPictures: {output}\nReport:   {report}");
        foreach (var failure in failures)
        {
            Console.WriteLine($"FAILED {failure}");
        }

        return failures.IsEmpty ? 0 : 1;
    }

    private static string? Start(string job, string output, string work, string[] only)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var argument in new[] { "--job", job, "--out", output, "--work", work, "--only", string.Join(',', only) }.Concat(ReportPc.Arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal; // the PC may be busy with something that matters
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Over already.
        }

        if (!process.WaitForExit(JobLimit))
        {
            process.Kill(entireProcessTree: true);
            return $"stopped after {JobLimit.TotalMinutes:0} minutes, it hung. The last lines of its part of the report say where";
        }

        return process.ExitCode == 0 ? null : $"ended with exit code {process.ExitCode}";
    }
}

/// <summary>One look in one situation: starts the app's parts, waits until they show it, and takes the pictures.</summary>
internal sealed class Job
{
    private const int Tallest = 3000;

    private readonly string _look;
    private readonly string _situation;
    private readonly string[] _only;
    private readonly Report _report;
    private readonly string _folder;
    private string _skin = "";

    private Job(string name, string output, string[] only)
    {
        (_look, _situation) = name.Split('-') is [var look, var situation] ? (look, situation) : throw new ArgumentException($"Not a job: {name}");
        _only = only;
        _folder = Path.Combine(output, _look, _situation);
        _report = new Report(output, name);
    }

    private bool IsNew => _look == "new";

    public static int Run(string name, string output, string work, string[] only)
    {
        Thread.CurrentThread.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var job = new Job(name, output, only);
        try
        {
            job.Run(work);
            job._report.Dispose();
            Environment.Exit(0); // whatever still runs (timers, the pipe) ends here
        }
        catch (Exception ex)
        {
            job._report.Failed("starting", ex);
            job._report.Dispose();
            Environment.Exit(1);
        }

        return 1;
    }

    private void Run(string work)
    {
        UseFolder(work);
        Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
        {
            _report.Add(e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _report.Add(e.Exception);
            e.SetObserved();
        };

        // Not the app's own App class: making one starts the whole app.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var file in new[]
                 {
                     "Themes/Tokens",
#if NEW_LOOK
                     "Views/NewPages",
#endif
                 }) // as in App.xaml
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/SpaceDeck;component/{file}.xaml", UriKind.Absolute) });
        }

        var skins = _situation.StartsWith("devices", StringComparison.Ordinal) ? new[] { "MonochromeDark", "Monochrome", "HighContrast", "FluentLight" }
            : IsNew || _situation == "calm" ? new[] { "MonochromeDark", "Monochrome", "Nord", "HighContrast" } : ["MonochromeDark", "Monochrome"];
        Wear(skins[0]);
        using var pc = new FakeCollector(_situation);
        var parts = new Parts(work, IsNew, pc);
        parts.Resolve<MainWindow>(); // makes everything the app makes at its start
        var tray = ReportPc.IsOn ? parts.Resolve<TrayReadout>() : null; // its icon is never shown; only the text counts
#if NEW_LOOK
        if (IsNew && _situation == "trouble")
        {
            MadeUpPc.RememberAlerts(parts.Resolve<AlertService>());
        }

        ActiveWarningsTile.Attach(parts.Resolve<StatusLineService>(), _ => { }, _ => { });
#endif
        Stage.Pump(200);
        if (_situation != "starting")
        {
            pc.Start();
            parts.Client.Start();
            Await(() => parts.Store.LastUpdate is not null, 30, "the first readings");
            Await(() => pc.Frames >= 6, 30, "enough readings for the alerts"); // three in a row
        }

        switch (_situation)
        {
            case "stopped":
                pc.IsPaused = true;
                Await(() => parts.Store.IsStale, 30, "the readings to count as stopped");
                break;
            case "gone":
                pc.RemoveGraphicsCard();
                Stage.Pump(3000);
                break;
        }

#if NEW_LOOK
        if (_situation is "trouble" or "cooler" or "gone" or "stopped" or "devicestrouble")
        {
            // For half a minute after a start what isn't there is waited for.
            Await(() => !parts.Store.IsSettling, 60, "the half minute after the start");
        }

        if (_situation == "gone")
        {
            // A card that dropped out just now is waited for as long. The status line has a clock of its own for that, which can be put on.
            typeof(StatusLineService).GetProperty("ClockMs", BindingFlags.Instance | BindingFlags.NonPublic) // not in 0.3.0
                ?.SetValue(parts.Resolve<StatusLineService>(), () => Environment.TickCount64 + DeviceWait.DurationMs);
        }

        if (_situation == "full")
        {
            bool IsFull(string id) => parts.Store.SensorsById[id] is var sensor && ReadingStates.StateOf(sensor, ReadingStates.FactsOf(sensor)).State == BarState.FullLoad;
            Await(() => IsFull(MadeUpPc.CpuLoad) && IsFull(MadeUpPc.CpuPower) && IsFull(MadeUpPc.FullFan), 40, "full load to count"); // after 10 seconds; power's maximum counts only once the processor was busy for a while
        }
#endif
        Stage.Pump(1500);
        if (tray is not null)
        {
            _skin = skins[0];
            Await(() => !parts.Store.IsSettling, 60, "the half minute after the start");
            Guard("the sidebar and the cooler's dashboard", () => ReportPc.AddDashboards(parts));
            Guard("the texts", () => WriteTexts(parts));
        }

        _report.Startup();

        var main = new Stage(parts.Resolve<MainWindow>());
        parts.Resolve<MainViewModel>().SetWindowShown(true); // pages that ask for something do so only in a shown window
        for (var i = 0; i < skins.Length; i++)
        {
            Wear(skins[i]);
            main.TakeSkin();
            Stage.Pump(700);
            _report.Startup($"changing to {skins[i]}");
#if NEW_LOOK
            if (_situation == "full")
            {
                ShootFull(parts, main, isFirst: i == 0);
                continue;
            }
#endif
#if DEVICE_CARDS
            if (_situation.StartsWith("devices", StringComparison.Ordinal))
            {
                ShootDevices(parts, main, isFirst: i == 0);
                continue;
            }
#endif
            if (ReportPc.IsOn)
            {
                ShootReport(parts, main);
#if DEVICE_CARDS
                if (IsNew)
                {
                    ShootDevices(parts, main, isFirst: false);
                }
#endif
                break; // one skin: these pictures are for what is shown, not for the colors
            }

            if (_situation == "cooler")
            {
                ShootSilentCooler(parts, main, isFirst: i == 0);
                continue;
            }

            Shoot(parts, main, pc, isFirst: i == 0);
        }

#if NEW_LOOK
        if (IsNew && _situation == "trouble")
        {
            // The last of all: silenced it stays until it clears, and the other pictures show the button.
            Wear(skins[0]);
            main.TakeSkin();
            Stage.Pump(700);
            Guard("silencing an alert", () => parts.Resolve<AlertService>().Silence(parts.Resolve<AlertService>().Active.First(a => a.CanSilence).Sensor.Id));
            Take(main, "1320-alerts-silenced", 1320, 860, () => Open(parts, "alerts"));
        }

        if (IsNew && _situation == "gone")
        {
            // The last too: with another card in the PC the status line has a second button.
            pc.AddOtherGraphicsCard();
            Await(() => parts.Store.SensorsById.ContainsKey(MadeUpPc.OtherGpu + "/temperature/0"), 10, "the other graphics card");
            foreach (var skin in new[] { skins[0], "HighContrast" }) // its text is bigger
            {
                Wear(skin);
                main.TakeSkin();
                Stage.Pump(1500);
                foreach (var width in new[] { 1320, 1080, 768 })
                {
                    Take(main, $"{width}-overview-other-card", width, 860, () => Open(parts, "overview"));
                }
            }
        }
#endif
    }

    private void Await(Func<bool> done, int seconds, string what)
    {
        if (!Stage.Wait(done, TimeSpan.FromSeconds(seconds)))
        {
            _report.Add($"WAITED {seconds} s in vain for {what}; the pictures are taken anyway");
        }
    }

    private void Wear(string skin)
    {
        _skin = skin;
#if NEW_LOOK
        SkinManager.Apply(skin, IsNew);
#else
        SkinManager.Apply(skin);
#endif
    }

    /// <summary>AppSettings.UseDirectory is internal, and 0.2.3 doesn't know this tool.</summary>
    private static void UseFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        typeof(AppSettings).GetMethod("UseDirectory", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(null, [folder]);
        if (!string.Equals(AppSettings.Directory, folder, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The settings folder couldn't be changed: stopping before anything touches the real one.");
        }
    }

    // ── What is photographed ────────────────────────────────────────────

    /// <param name="isFirst">The first skin gets every width and the whole length of long pages; the others the usual size.</param>
    private void Shoot(Parts parts, Stage main, FakeCollector pc, bool isFirst)
    {
        var isCalm = _situation == "calm";
        double[] widths = IsNew ? [1320, 960, 768] : [1320, 960]; // the classic window can't be narrower
        var everyPage = isCalm || _situation == "trouble";
        var few = new[] { "overview", "sensors-sensors", "sensors-fans", "sensors-voltages", "history-history", "alerts", "stability", "screens-cooler", "settings-diagnostics", "voltages", "fans", "diagnostics" };
        foreach (var width in widths)
        {
            foreach (var (name, open) in Pages(parts))
            {
                var isWanted = width == widths[0] ? isFirst ? everyPage || few.Contains(name) : isCalm || name is "overview" or "alerts"
                    : isFirst || _skin == "HighContrast" // its text is bigger
                        ? isCalm || name is "overview" or "alerts" or "sensors-sensors" or "screens-cooler"
                        : name == "overview";
                if (isWanted)
                {
                    Take(main, $"{width}-{name}", width, 860, open, isWhole: isFirst && width == widths[0]);
                }
            }
        }

        var dashboards = parts.Resolve<DashboardViewModel>();
        void Dashboard(string id)
        {
            Open(parts, "overview");
            dashboards.Selected = dashboards.Dashboards.First(d => d.Id == id);
        }

        if (isCalm)
        {
            foreach (var width in isFirst ? widths : [widths[0]])
            {
                Take(main, $"{width}-dashboard-more", width, 860, () => Dashboard("more"), isWhole: isFirst);
                Take(main, $"{width}-edit-main", width, 860, () =>
                {
                    Dashboard("main");
                    dashboards.IsEditing = true;
                });
                if (isFirst && width == widths[0])
                {
                    Take(main, $"{width}-edit-sidebar", width, 860, () => Dashboard("sidebar"));
                    Take(main, $"{width}-edit-cooler", width, 860, () => Dashboard("cooler"));
#if NEW_LOOK
                    if (IsNew) // undone again here, so the pictures after it show Main as it was
                    {
                        Take(main, $"{width}-edit-after-a-change", width, 860, () =>
                        {
                            Dashboard("main");
                            dashboards.Selected!.DeleteTileCommand.Execute(dashboards.Selected.Tiles[^1]);
                        });
                        Take(main, $"{width}-edit-done", width, 860, () => dashboards.IsEditing = false);
                        Guard("undoing the change", () => dashboards.UndoCommand.Execute(null));
                    }
#endif
                }

                Guard("leaving edit mode", () => dashboards.IsEditing = false);
            }
        }

        Guard("going back to Main", () => Dashboard("main"));

        // The sidebar at the height a 1440-pixel monitor leaves it.
        var sidebarWidth = SidebarWidth(parts);
        FrameworkElement Sidebar() => MakeSidebar(parts);
        TakeOwn("sidebar", sidebarWidth, 1392, Sidebar);
        if (isFirst)
        {
            TakeOwn("sidebar-1080p", sidebarWidth, 1032, Sidebar); // fits by getting smaller
            TakeOwn("own-window", 1280, 800, () => new DashboardWindow(new DashboardWindowState(), () => { }, dashboards.Dashboards.First(d => d.Id == "main"), () => dashboards.Dashboards, parts.Store));
        }

        if (_situation != "starting")
        {
            TakeCooler(parts, dashboards.Dashboards.First(d => d.Id == "cooler"));
        }

#if NEW_LOOK
        if (isFirst && IsNew && _situation is ("calm" or "trouble" or "stopped")) // the same in every skin and look
        {
            CoolerDisplays(parts, main);
        }

        if (isFirst && IsNew && _situation == "trouble")
        {
            LongHistory(parts, main);
        }
#endif

        if (isFirst && _situation is "calm" or "trouble")
        {
            Take(main, "150-percent-overview", 1320, 860, () => Open(parts, "overview"), scale: 1.5);
            TakeOwn("150-percent-sidebar", sidebarWidth, 920, Sidebar, scale: 1.5);
            Take(main, "150-percent-sensors", 1320, 860, () => Open(parts, "sensors"), scale: 1.5);
        }

        if (isCalm)
        {
            Dialogs(parts, dashboards, all: isFirst || _skin == "HighContrast");
        }

#if NEW_LOOK
        if (IsNew)
        {
            PartDashboards(parts, main, isFirst);
        }

        if (IsNew && _situation == "trouble")
        {
            RestartPanel(parts, pc);
        }

        if (IsNew && _situation == "gone")
        {
            TakeOwn("dialog-replace-sensor", null, null, () => new RelinkWindow(new RelinkViewModel(parts.Store, "lhm:/gpu-nvidia/0/temperature/0")));
        }
#endif
    }

    /// <summary>The PC of a hardware report (<see cref="ReportPc"/>) as somebody sees it who just installed SpaceDeck on it.</summary>
    private void ShootReport(Parts parts, Stage main)
    {
        Take(main, "1320-overview", 1320, 860, () => Open(parts, "overview"), isWhole: true);
        TakeOwn("sidebar", SidebarWidth(parts), 1392, () => MakeSidebar(parts));
        foreach (var (name, open) in Pages(parts))
        {
            if (name != "overview" && !name.StartsWith("settings-", StringComparison.Ordinal) || name == "settings-diagnostics")
            {
                Take(main, $"1320-{name}", 1320, 860, open, isWhole: true);
            }
        }

#if NEW_LOOK
        if (IsNew)
        {
            foreach (var group in parts.Store.Sensors.Where(s => s.HardwareKind is HardwareKind.Cpu or HardwareKind.Gpu or HardwareKind.SuperIo).Select(s => (s.GroupName, s.HardwareKind)).Distinct().ToList())
            {
                Take(main, $"1320-sensors-part-{group.HardwareKind}-{Regex.Replace(group.GroupName, "[^A-Za-z0-9]+", "-")}", 1320, 1400, () =>
                {
                    parts.Resolve<MainViewModel>().Open("sensors/sensors");
                    Stage.Pump(200);
                    Tree.ShowGroup(main.Root, group.GroupName);
                });
            }

            PartDashboards(parts, main, isFirst: true);
            foreach (var design in PumpDisplays.All)
            {
                TakeOwn("cooler-" + design.Id, 480, 480, () => new PumpDisplayElement { Design = design.Id, Model = PumpDisplaySource.Of(parts.Store, MadeUpPc.Cooler) }, settle: 10);
            }
        }
#endif

        TakeCooler(parts, parts.Resolve<DashboardViewModel>().Dashboards.First(d => d.Id == "cooler"));
        TakeOwn("dialog-sidebar-new", null, null, () => new SidebarBuilderWindow(new SidebarBuilderViewModel(parts.Store, 3)));
    }

    /// <summary>What isn't in a picture: the tray icon's text, and which alerts are on.</summary>
    private void WriteTexts(Parts parts)
    {
        var icon = typeof(TrayService).GetField("_icon", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parts.Resolve<TrayService>())!;
        var text = new StringBuilder().AppendLine("TRAY").AppendLine((string?)icon.GetType().GetProperty("Text")!.GetValue(icon)).AppendLine().AppendLine("ALERTS");
        foreach (var alert in parts.Resolve<AlertService>().Active)
        {
            text.AppendLine($"{alert.Sensor.GroupName} | {alert.Sensor.Name} | {alert.Sensor.DisplayValue}");
        }

        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "texts.txt"), text.ToString());
    }

    /// <summary>Only the cooler is silent, so nothing more serious hides what is said about it: the places that say it.</summary>
    private void ShootSilentCooler(Parts parts, Stage main, bool isFirst)
    {
        string[] places = IsNew ? ["overview", "sensors-fans", "alerts", "settings-diagnostics", "screens-cooler"]
            : ["overview", "fans", "alerts", "diagnostics", "settings"]; // the cooler's screen is on the classic Settings page
        foreach (var (name, open) in Pages(parts))
        {
            if (places.Contains(name))
            {
                Take(main, $"1320-{name}", 1320, 860, open, isWhole: isFirst);
            }
        }

        TakeOwn("sidebar", SidebarWidth(parts), 1392, () => MakeSidebar(parts));
        TakeCooler(parts, parts.Resolve<DashboardViewModel>().Dashboards.First(d => d.Id == "cooler"));
    }

#if DEVICE_CARDS
    /// <summary>
    /// The dashboard "All devices" as "New dashboard" makes it: at the size of the approved drawing (1356 x 985), narrow, and the
    /// whole of it. There only while its pictures are taken.
    /// </summary>
    private void ShootDevices(Parts parts, Stage main, bool isFirst)
    {
        var dashboards = parts.Resolve<DashboardViewModel>();
        var document = DefaultDashboard.CreateStarter(DashboardStarter.AllDevices, parts.Store.Sensors).Document;
        document.Id = "devices";
        Guard("a tile for each device", () => // as DashboardViewModel.AddStarter does it
        {
            var all = document.Tiles[0];
            var devices = DeviceCards.Split(CardSensors(parts.Store), all);
            DeviceTiles.Replace(document, all, devices.Shown, devices.Hidden);
        });
        DashboardDocumentViewModel? made = null;
        Guard("adding the Devices dashboard", () => made = dashboards.AddDashboard(document));
        if (made is null)
        {
            return;
        }

        void Show()
        {
            Open(parts, "overview");
            dashboards.Selected = made;
        }

        void Remove() => Guard("removing the Devices dashboard", () =>
        {
            Open(parts, "overview");
            dashboards.Selected = dashboards.Dashboards.First(d => d != made);
            Stage.Pump(50);
            dashboards.Dashboards.Remove(made);
            made.Dispose();
        });

        foreach (var width in isFirst ? new double[] { 1356, 960, 768, 1920 } : [1356, 960])
        {
            Take(main, $"{width}-devices", width, 985, Show, isWhole: true);
        }

        if (isFirst)
        {
            Take(main, "150-percent-devices", 1356, 985, Show, scale: 1.5, isWhole: true);
            Take(main, "1356-devices-edit", 1356, 985, () =>
            {
                Show();
                dashboards.IsEditing = true;
            }, isWhole: true);

            EditDevices(main, made);
            Guard("leaving edit mode", () => dashboards.IsEditing = false);
            Take(main, "1356-devices-memory-on-top", 1356, 985, Show, isWhole: true); // EditDevices moved it
            Guard("edit mode again", () =>
            {
                dashboards.IsEditing = true;
                Stage.Pump(300);
            });
            EditReadings(main, made);
            Guard("leaving edit mode again", () => dashboards.IsEditing = false);
            Take(main, "1356-devices-readings-moved", 1356, 985, Show, isWhole: true);
            TakeOwn("devices-own-window", 1356, 985, () => new DashboardWindow(new DashboardWindowState(), () => { }, made, () => dashboards.Dashboards, parts.Store));
        }

        if (!ReportPc.IsOn)
        {
            DeviceWindows(parts);
        }

        Remove();
        if (isFirst)
        {
            // With one color for everything, chosen before the tiles are made, as after a start.
            var plain = document.Clone("One color");
            plain.Id = "devices-one";
            plain.Tiles.ForEach(t => t.OneColour = "#70baff");
            Guard("adding the one with one color", () => made = dashboards.AddDashboard(plain));
            Take(main, "1356-devices-one-color", 1356, 985, Show);
            Remove();
        }
    }
#endif

#if DEVICE_CARDS
/// <summary>
    /// While editing: one device chosen, the same one being dragged, and the memory's tile put at the top. The hidden window can have neither the
    /// keyboard nor the mouse, so what they cause is done here.
    /// </summary>
    private void EditDevices(Stage main, DashboardDocumentViewModel made)
    {
        const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;
        const int columns = -2, rows = 3;
        DashboardCanvas Canvas() => Tree.Of<DashboardCanvas>(main.Root).First(c => c.IsVisible);
        Grid Chrome(TileViewModel tile) => Tree.Of<Grid>(Canvas()).First(g => g.Name == "Chrome" && g.DataContext == tile && g.IsVisible);
        var chosen = made.Tiles.FirstOrDefault(t => t.Spec.Hardware == MadeUpPc.Gpu) ?? made.Tiles[0];

        void Choose(bool isChosen)
        {
            Panel.SetZIndex((UIElement)Tree.Of<ItemsControl>(Canvas()).First(i => i.Name == "TilesHost").ItemContainerGenerator.ContainerFromItem(chosen), isChosen ? 5 : 0);
            foreach (var part in Chrome(chosen).Children.OfType<FrameworkElement>().Where(p => p.Name is "Outline" or "Chosen" or "Tools"))
            {
                part.ClearValue(UIElement.VisibilityProperty);
                if (isChosen)
                {
                    part.Visibility = part.Name == "Outline" ? Visibility.Collapsed : Visibility.Visible;
                }
            }
        }

        Take(main, "1356-devices-edit-chosen", 1356, 985, () => Choose(true));
        Take(main, "1356-devices-edit-dragging", 1356, 985, () =>
        {
            var canvas = Canvas();
            var surface = Tree.Of<Button>(Chrome(chosen)).First(b => b.Name == "Surface");
            surface.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            var captured = typeof(DashboardCanvas).GetField("_captured", inside)!;
            captured.SetValue(canvas, null); // else the drag ends with the capture, and with it the real mouse would move the tile
            System.Windows.Input.Mouse.Capture(null);
            Stage.Pump(100);
            var panel = Tree.Of<DashboardGridPanel>(canvas).First();
            var container = (FrameworkElement)typeof(DashboardCanvas).GetField("_container", inside)!.GetValue(canvas)!;
            container.RenderTransform = new TranslateTransform((columns * panel.ColumnPitch) + 21, (rows * DashboardGridPanel.RowPitch) - 17);
            var cells = chosen.Cells;
            typeof(DashboardCanvas).GetMethod("ShowGhost", inside)!.Invoke(canvas, [cells with { Col = Math.Max(0, cells.Col + columns), Row = cells.Row + rows }]);
        });
        Guard("ending the drag", () => typeof(DashboardCanvas).GetMethod("EndDrag", inside)!.Invoke(Canvas(), [false]));
        Guard("choosing none", () => Choose(false));
        Guard("the memory's tile on top", () =>
        {
            var memory = made.Tiles.First(t => t.Spec.Hardware == DeviceCards.MemoryKey);
            made.CommitLayout(memory, memory.Cells with { Col = 0, Row = 0 });
        });
        Take(main, "1356-devices-edit-memory-on-top", 1356, 985, () => { }, isWhole: true);
    }

        /// <summary>
    /// While editing: a reading over another device's card, one whose corner is pulled, one over the free dashboard; and what comes of it.
    /// By the methods the mouse's events call (ReadingDrag.cs), as the hidden window has no mouse.
    /// </summary>
    private void EditReadings(Stage main, DashboardDocumentViewModel made)
    {
        DashboardCanvas Canvas() => Tree.Of<DashboardCanvas>(main.Root).First(c => c.IsVisible);
        DashboardGridPanel Grid() => Tree.Of<DashboardGridPanel>(Canvas()).First();
        object? Call(string method, params object[] with) => typeof(DashboardCanvas).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Canvas(), with);
        ReadingHandle Handle(string hardware, string label) => Tree.Of<ReadingHandle>((DependencyObject)Call("HandlesOf", made.Tiles.First(t => t.Spec.Hardware == hardware))!).First(h =>
        {
            var entry = typeof(ReadingHandle).GetProperty("Entry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(h)!;
            return (string?)entry.GetType().GetProperty("Label", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(entry) == label;
        });
        Point On(ReadingHandle handle, double x, double y) => handle.TranslatePoint(new Point(handle.ActualWidth * x, handle.ActualHeight * y), Grid());
        void Hold(ReadingHandle handle, Point to, bool onGrip)
        {
            var from = On(handle, onGrip ? 1 : 0.5, onGrip ? 1 : 0.5);
            Call("PressReading", handle, from, onGrip);
            Call("DragReadingTo", from + ((to - from) / 2));
            Call("DragReadingTo", to);
        }

        void Drop(string what) => Guard(what, () =>
        {
            Call("DropReading");
            Stage.Pump(200);
        });

        Take(main, "1356-devices-edit-reading-dragging", 1356, 985, () => Hold(Handle(MadeUpPc.Cpu, "Load"), On(Handle(MadeUpPc.Gpu, "Hot spot"), 0.2, 0.5), onGrip: false));
        Drop("a reading on another device's card");
        Take(main, "1356-devices-edit-reading-resizing", 1356, 985, () =>
        {
            var temperature = Handle(MadeUpPc.Cpu, "Temperature");
            Hold(temperature, On(temperature, 1, 1) + new Vector(200, 90), onGrip: true);
        });
        Drop("a reading made larger");
        Take(main, "1356-devices-edit-heading-dragging", 1356, 985, () => Hold(Handle(DeviceCards.BoardKey, "Voltages"), On(Handle(DeviceCards.BoardKey, "System"), 0.5, 0.1), onGrip: false));
        Drop("a heading in front of another");
        Take(main, "1356-devices-edit-reading-out", 1356, 985, () =>
        {
            var grid = Grid();
            var bottom = made.Tiles.Max(t => t.Row + t.RowSpan);
            Tree.Above<ScrollViewer>(grid).ScrollToEnd();
            Stage.Pump(100);
            Hold(Handle(DeviceCards.BoardKey, "System Fan #6"), new Point(5 * grid.ColumnPitch, (bottom + 0.5) * DashboardGridPanel.RowPitch), onGrip: false);
        });
        Drop("a reading of its own");
        Take(main, "1356-devices-edit-readings-moved", 1356, 985, () => { }, isWhole: true);
    }

    /// <summary>The app's own sensors for the cards; internal there.</summary>
    private static IReadOnlyList<CardSensor> CardSensors(SensorStore store) =>
        (IReadOnlyList<CardSensor>)typeof(SensorStore).Assembly.GetType("SpaceDeck.App.Services.DeviceReadings", throwOnError: true)!
            .GetMethod("Of", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(null, [store])!;

    /// <summary>The windows that open from the Devices dashboard: rows of the biggest cards, the colors, and one reading by itself.</summary>
    private void DeviceWindows(Parts parts)
    {
        var store = parts.Store;
        var spec = new TileSpec { Type = WidgetType.Devices };
        IReadOnlyList<DeviceCard> cards = [];
        Guard("the device cards", () => cards = DeviceCards.Build(CardSensors(store), spec));
        foreach (var (name, hardware) in new[] { ("processor", MadeUpPc.Cpu), ("graphics-card", MadeUpPc.Gpu), ("motherboard", MadeUpPc.Chip) })
        {
            TakeOwn("dialog-choose-readings-" + name, null, null, () =>
            {
                var card = cards.First(c => c.AllSensorIds.Any(id => id.StartsWith(hardware + "/", StringComparison.Ordinal)));
                return new ChooseReadingsWindow(new ChooseReadingsViewModel(store, card, [.. card.AllSensorIds.Select(id => store.SensorsById[id])], spec.Clone()));
            });
        }

        TakeOwn("dialog-tile-add-device", null, null, () => new TileEditorWindow(new TileEditorViewModel(store, new TileSpec { Type = WidgetType.Devices, Hardware = MadeUpPc.Gpu })));
        TakeOwn("dialog-reading-colors", null, null, () => new ReadingColoursWindow(new ReadingColoursViewModel(spec.Clone(), () => { })));
        TakeOwn("dialog-reading-colors-one", null, null, () =>
        {
            var one = spec.Clone();
            one.OneColour = "#12ab34"; // a color of one's own
            return new ReadingColoursWindow(new ReadingColoursViewModel(one, () => { }));
        });
        foreach (var (name, id) in new[] { ("temperature", MadeUpPc.CpuPackage), ("load", MadeUpPc.CpuLoad), ("coolant", MadeUpPc.Coolant) })
        {
            TakeOwn("dialog-reading-" + name, null, null, () =>
            {
                var sensor = store.SensorsById[id];
                var ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ReadingColours.For(spec, sensor.Kind)));
                return new ReadingDetailWindow(new ReadingDetailViewModel(store, sensor, ink) { EditLimits = _ => { } }, true);
            }, settle: 1200); // it asks for an hour of history
        }
    }
#endif

    private static double SidebarWidth(Parts parts) => (parts.Settings.Sidebar.Columns * GridLayout.ColumnPitchPx) - GridLayout.GapPx + 16 + 10 + 1; // SidebarWindow.Dock

    private static SidebarWindow MakeSidebar(Parts parts)
    {
        var dashboards = parts.Resolve<DashboardViewModel>();
#if NEW_LOOK
        var window = new SidebarWindow(parts.Settings.Sidebar, () => { }, () => dashboards.Dashboards, () => { }, parts.Store, parts.Resolve<StatusLineService>());
#else
        var window = new SidebarWindow(parts.Settings.Sidebar, () => { }, () => dashboards.Dashboards, () => { }, parts.Store);
#endif
        window.ShowDashboard(dashboards.Dashboards.First(d => d.Id == "sidebar"));
        return window;
    }

#if NEW_LOOK
    /// <summary>
    /// The PC at full load, and what the other situations have no room for: long lists scrolled to where their first picture
    /// ends, and the choice of cooler displays. A job of its own, so that the longest one doesn't get longer.
    /// </summary>
    private void ShootFull(Parts parts, Stage main, bool isFirst)
    {
        Take(main, "1320-overview", 1320, 860, () => Open(parts, "overview"), isWhole: isFirst);
        TakeOwn("sidebar", SidebarWidth(parts), 1392, () => MakeSidebar(parts));
        if (isFirst)
        {
            Take(main, "1320-sensors-fans", 1320, 860, () => Open(parts, "fans"));
            var memory = parts.Store.SensorsById["lhm:/ram/load/0"].GroupName;
            Take(main, "1320-sensors-memory", 1320, 860, () =>
            {
                Open(parts, "sensors");
                Stage.Pump(200);
                Tree.ShowGroup(main.Root, memory);
            });
            TakeOwn("dialog-tile-add-memory", null, null, () => new TileEditorWindow(new TileEditorViewModel(parts.Store, null)), then: stage => Tree.ShowGroup(stage.Root, memory));
        }

        CoolerPicker(parts, main, isFirst);
    }

    /// <summary>Screens, Cooler screen with the ready-made displays: every display of the list, one that grows, and the chooser of a color.</summary>
    private void CoolerPicker(Parts parts, Stage main, bool isFirst)
    {
        if (parts.Resolve<CoolerScreenService>().Screens.FirstOrDefault() is not { } screen)
        {
            Guard("the cooler displays", () => throw new InvalidOperationException("The made-up cooler's screen isn't there."));
            return;
        }

        // The displays wholly in view with this one's row at the top, under its group's heading.
        List<object> Show(PumpDisplayChoice display)
        {
            parts.Resolve<MainViewModel>().Open("screens/cooler");
            screen.GetType().GetProperty("DisplayGroup")?.SetValue(screen, display.Group); // one group at a time since the version after 0.3.0
            Stage.Pump(200);
            var picker = Tree.Of<PumpDisplayPicker>(main.Root).First(p => p.IsVisible);
            Tree.ScrollTo(picker, above: 64); // the page, with the row's title over the list
            var items = Tree.Of<ListBoxItem>(picker).ToList();
            var list = Tree.ScrollTo(items.First(i => i.DataContext == display), above: 72);
            return [.. items.Where(i => i.TranslatePoint(default, list).Y >= 0 && i.TranslatePoint(new Point(0, i.ActualHeight), list).Y <= list.ActualHeight - list.Padding.Bottom).Select(i => i.DataContext)];
        }

        var (content, shown) = (screen.ContentMode, screen.Display);
        Guard("choosing a ready-made display", () => screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Display));
        double[] widths = isFirst || _skin == "HighContrast" ? [1320, 960, 768] : [1320];
        foreach (var width in widths)
        {
            // As many pictures as it takes until each display was wholly in one.
            var seen = new HashSet<object>();
            var count = 0;
            foreach (var display in isFirst ? screen.Displays : screen.Displays.Take(1))
            {
                if (!seen.Contains(display))
                {
                    Take(main, $"{width}-picker-{++count}", width, 860, () => seen.UnionWith(Show(display)));
                }
            }

            if (isFirst)
            {
                Guard($"every display in a picture at {width}", () =>
                {
                    if (screen.Displays.Where(d => !seen.Contains(d)).Select(d => d.Name).ToList() is { Count: > 0 } missing)
                    {
                        throw new InvalidOperationException("Not in any picture: " + string.Join(", ", missing));
                    }
                });
            }
        }

        // "Grows with" is there only for these.
        Guard("choosing a growing display", () => screen.Display = screen.Displays.First(d => d.Design.IsGrowing));
        foreach (var width in widths)
        {
            Take(main, $"{width}-picker-growing-chosen", width, 860, () => Show(screen.Display!));
        }

        if (isFirst)
        {
            Take(main, "1320-picker-growing-chosen-page", 1320, 1700, () => Show(screen.Display!));
        }

        Guard("going back to the first display", () => screen.Display = shown);

        // What opens under a color: a popup would come up as a window on the owner's screen, so only what is in it.
        TakeOwn("cooler-color-chooser", 344, null, () =>
        {
            var view = new PumpColoursView();
            var popup = (System.Windows.Controls.Primitives.Popup)view.FindName("Chooser");
            var inside = (FrameworkElement)popup.Child;
            popup.Child = null;
            inside.DataContext = screen.Colours.Slots[0]; // as PumpColoursView.OnSwatch
            return new Border { Padding = new Thickness(24), Resources = view.Resources, Child = inside };
        });
        Guard("going back to the dashboard", () => screen.ContentMode = content);
    }

    /// <summary>History over a day and over a month, with alerts and the crash on them (<see cref="MadeUpPc.EarlierAlerts"/>, FakeCollector.Stability).</summary>
    private void LongHistory(Parts parts, Stage main)
    {
        var range = parts.Resolve<HistoryViewModel>().Range;
        var before = range.ChosenSeconds;
        foreach (var (name, days) in new[] { ("1-day", 1), ("30-days", 30) })
        {
            Take(main, $"1320-history-{name}", 1320, 860, () =>
            {
                parts.Resolve<MainViewModel>().Open("history/history");
                Stage.Pump(100);
                range.ChosenSeconds = days * 86_400;
                Stage.Wait(() => !range.IsLoading && range.ToUnixMs - range.FromUnixMs == days * 86_400_000L && range.MarkEntries.Count > 0, TimeSpan.FromSeconds(10));
            }, isWhole: true);
        }

        Guard("going back to the range before", () => range.ChosenSeconds = before);
    }
#endif

    /// <summary>Every page and tab of the look that is on: picture name and how to get there.</summary>
    private IEnumerable<(string Name, Action Open)> Pages(Parts parts)
    {
        var view = parts.Resolve<MainViewModel>();
#if NEW_LOOK
        if (IsNew)
        {
            foreach (var page in view.Pages)
            {
                string[] tabs = page.Page switch
                {
                    TabbedPageViewModel tabbed => [.. tabbed.Tabs.Select(t => t.Key)],
                    SettingsPageViewModel settings => [.. settings.Groups.Select(g => g.Key)],
                    _ => [],
                };
                if (tabs.Length == 0)
                {
                    yield return (page.Key, () => view.Open(page.Key));
                }

                foreach (var tab in tabs)
                {
                    yield return ($"{page.Key}-{tab}", () =>
                    {
                        view.Open($"{page.Key}/{tab}");
                        if (page.Key == "history" && tab == "history" && _situation != "starting")
                        {
                            var range = parts.Resolve<HistoryViewModel>().Range; // else a picture of an empty chart
                            Stage.Wait(() => !range.IsLoading && range.ToUnixMs > range.FromUnixMs, TimeSpan.FromSeconds(5));
                        }
                    });
                }

                if (page.Page is SettingsPageViewModel search && _situation == "calm")
                {
                    yield return ("settings-search", () =>
                    {
                        view.Open(page.Key);
                        search.SearchText = "tray";
                    });
                }
            }

            yield break;
        }
#endif
        foreach (var item in view.NavItems)
        {
            yield return (item.Key, () => view.SelectedNav = item);
        }
    }

    private static void Open(Parts parts, string key)
    {
        var view = parts.Resolve<MainViewModel>();
        view.SelectedNav = view.NavItems.First(n => n.Key == key); // the classic keys lead to the right page in both looks
    }

    /// <summary>Every dialog, without its title bar. Never through DialogService: that shows them.</summary>
    private void Dialogs(Parts parts, DashboardViewModel dashboards, bool all)
    {
        var store = parts.Store;
        TileSpec Tile(string dashboard, Func<TileSpec, bool> which) => dashboards.Dashboards.First(d => d.Id == dashboard).Document.Tiles.First(which);

        TakeOwn("dialog-tile-number", null, null, () => new TileEditorWindow(new TileEditorViewModel(store, Tile("main", t => t.Type == WidgetType.BigNumber))));
        TakeOwn("dialog-tile-section", null, null, () => new TileEditorWindow(new TileEditorViewModel(store, Tile("sidebar", t => t.Section == "gpu"))));
        if (!all)
        {
            return;
        }

        TakeOwn("dialog-tile-add", null, null, () => new TileEditorWindow(new TileEditorViewModel(store, null)));
        TakeOwn("dialog-tile-chart", null, null, () => new TileEditorWindow(new TileEditorViewModel(store, Tile("main", t => t.Type == WidgetType.Chart))));
        TakeOwn("dialog-sidebar-new", null, null, () => new SidebarBuilderWindow(new SidebarBuilderViewModel(store, 3)));
        TakeOwn("dialog-sidebar-update", null, null, () => new SidebarBuilderWindow(new SidebarBuilderViewModel(store, 3, dashboards.Dashboards.First(d => d.Id == "sidebar").Document)));
        TakeOwn("dialog-sensor", null, null, () => new SensorEditWindow(new SensorEditViewModel(store.SensorsById[MadeUpPc.CpuPackage], store.Customizations, store.TemperatureUnit)));
        TakeOwn("dialog-calculated", null, null, () => new CalculatedSensorWindow(new CalculatedSensorViewModel(store, parts.Settings.CalculatedSensors[0])));
        var rule = parts.Settings.Automation.Rules;
        TakeOwn("dialog-rule-program", null, null, () => new RuleEditorWindow(new RuleEditorViewModel(store, ["Full speed", "Quiet", "Smooth Ramps"], ["dwarfort", "explorer"], rule[0])));
        TakeOwn("dialog-rule-sensor", null, null, () => new RuleEditorWindow(new RuleEditorViewModel(store, ["Full speed", "Quiet", "Smooth Ramps"], ["dwarfort", "explorer"], rule[1])));
        TakeOwn("dialog-name", null, null, () => new PromptWindow("New dashboard", "Name", "Dashboard 2"));
        TakeOwn("dialog-recording", null, null, () => new RecordingSummaryWindow(new RecordingSummaryViewModel(parts.Resolve<RecordingService>().List()[0], store.TemperatureUnit)));
#if NEW_LOOK
        TakeOwn("dialog-limits", null, null, () => new SpaceDeck.App.Views.Pages.SensorLimitWindow(parts.Resolve<AlertsViewModel>().Rows.First(r => r.Sensor.Id == MadeUpPc.CpuPackage)));
#endif
    }

#if NEW_LOOK
    /// <summary>
    /// A dashboard with a group for each part of the PC, and what "New dashboard" makes: as a page, in a window and on the
    /// cooler. There only while their pictures are taken, so the tabs in the other pictures stay the owner's.
    /// </summary>
    private void PartDashboards(Parts parts, Stage main, bool isFirst)
    {
        var dashboards = parts.Resolve<DashboardViewModel>();
        var isCalm = _situation is "calm" or ReportPc.Situation;

        // Also what "New dashboard" makes of these sensors, once: its rows must fit the screen, so nothing scrolls.
        var starters = !isFirst || !isCalm ? [] : Enum.GetValues<DashboardStarter>().Where(s => s.ToString() != "AllDevices").Select(starter => // ShootDevices has that one
        {
            var document = DefaultDashboard.CreateStarter(starter, parts.Store.Sensors).Document;
            document.Id = "starter-" + starter.ToString().ToLowerInvariant();
            return document;
        }).ToList();
        foreach (var document in ReportPc.IsOn ? starters : starters.Prepend(MadeUpPc.PartDashboard()))
        {
            DashboardDocumentViewModel? made = null;
            Guard("adding " + document.Id, () => made = dashboards.AddDashboard(document));
            if (made is null)
            {
                continue;
            }

            void Show()
            {
                Open(parts, "overview");
                dashboards.Selected = made;
            }

            if (document.Screen is { IsMonitor: true } monitor)
            {
                TakeOwn(document.Id, monitor.Width, monitor.Height, () => new DashboardWindow(new DashboardWindowState(), () => { }, made, () => dashboards.Dashboards, parts.Store));
            }
            else if (document.Screen is not null)
            {
                if (_situation != "starting")
                {
                    TakeCooler(parts, made, document.Id);
                }
            }
            else
            {
                double[] widths = isFirst && isCalm ? [1344, 960, 768] : [1344]; // 1344 x 960: the approved pictures
                foreach (var width in widths)
                {
                    Take(main, $"{width}-{document.Id}", width, 960, Show, isWhole: isFirst);
                }

                if (isFirst)
                {
                    TakeOwn(document.Id + "-own-window", 1344, 960, () => new DashboardWindow(new DashboardWindowState(), () => { }, made, () => dashboards.Dashboards, parts.Store));
                }

                if (isFirst && isCalm && !document.Id.StartsWith("starter-", StringComparison.Ordinal))
                {
                    Take(main, $"150-percent-{document.Id}", 1344, 960, Show, scale: 1.5);
                    Take(main, $"1344-{document.Id}-edit", 1344, 960, () =>
                    {
                        Show();
                        dashboards.IsEditing = true;
                    });
                    Guard("leaving edit mode", () => dashboards.IsEditing = false);
                    TakeOwn($"dialog-tile-{document.Id}", null, null, () => new TileEditorWindow(new TileEditorViewModel(parts.Store, made.Document.Tiles.First(t => t.Section == "gpu"))));
                }
            }

            Guard("removing " + document.Id, () =>
            {
                Open(parts, "overview");
                dashboards.Selected = dashboards.Dashboards.FirstOrDefault(d => d.Id == "main") ?? dashboards.Dashboards[0];
                Stage.Pump(50);
                dashboards.Dashboards.Remove(made);
                made.Dispose();
            });
        }
    }

    /// <summary>"Restart cooler USB" in every state the collector can report. The question is asked, never answered.</summary>
    private void RestartPanel(Parts parts, FakeCollector pc)
    {
        var model = parts.Resolve<CoolerRestartViewModel>();
        var now = DateTimeOffset.UtcNow;
        var offered = pc.CoolerSilent;
        var run = new CoolerRestartRun(now.AddMinutes(-1).ToUnixTimeMilliseconds(), 1, 0, 2910, 1240);
        (string Name, CoolerRestartMessage Message)[] states =
        [
            ("offered", offered),
            ("blocked-pump-slow", offered with { Block = CoolerRestartBlock.PumpSlow, PumpRpm = 1180 }),
            ("blocked-cpu-hot", offered with { Block = CoolerRestartBlock.CpuHot, CpuCelsius = 97 }),
            ("blocked-too-soon", offered with { Block = CoolerRestartBlock.TooSoon, AvailableAtUnixMs = now.AddMinutes(9).ToUnixTimeMilliseconds() }),
            ("working", offered with { Block = CoolerRestartBlock.Running, Stage = CoolerRestartStage.Working, LastRun = run }),
            ("answering", offered with { Block = CoolerRestartBlock.Answering, Stage = CoolerRestartStage.AnsweringAgain, CoolantCelsius = 28.4f, LastRun = run }),
            ("no-answer", offered with { Stage = CoolerRestartStage.StillNoAnswer, LastRun = run }),
            ("windows-refused", offered with { Stage = CoolerRestartStage.WindowsRefused, LastRun = run }),
            ("pump-alarm", offered with { Block = CoolerRestartBlock.PumpSlow, Stage = CoolerRestartStage.StillNoAnswer, PumpRpm = 900, PumpAlarm = CoolerPumpAlarm.Slow,
                LastRun = run with { PumpLowestRpm = 900 } }), // it alarms below 1,000
        ];
        FrameworkElement Panel() => new Border { Padding = new Thickness(24), Child = new CoolerRestartPanel { DataContext = model } };
        void Say(CoolerRestartMessage message)
        {
            pc.Send(message);
            if (!Stage.Wait(() => parts.Store.CoolerRestart == message, TimeSpan.FromSeconds(5)))
            {
                _report.Add("The app didn't take in the cooler's new state");
            }
        }

        foreach (var (name, message) in states)
        {
            TakeOwn($"cooler-restart-{name}", 720, null, () =>
            {
                Say(message);
                return Panel();
            });
        }

        TakeOwn("cooler-restart-asking", 720, null, () =>
        {
            Say(offered);
            model.PrimaryCommand.Execute(null); // only asks
            return Panel();
        });
        Guard("closing the question", () => model.SecondaryCommand.Execute(null));
        Guard("going back to the state of this PC", () => Say(pc.CoolerState));
    }
#endif

    // ── Taking a picture ────────────────────────────────────────────────

    private bool IsWanted(string path) => _only.Length == 0 || _only.Any(o => path.Contains(o, StringComparison.OrdinalIgnoreCase));

    private string PathOf(string name) => Path.Combine(_folder, _skin, name + ".png");

    /// <summary>Something between two pictures: a failure is written down and the rest goes on.</summary>
    private void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _report.Failed(what, ex);
        }
    }

    /// <summary>A picture of the main window after <paramref name="open"/>.</summary>
    private void Take(Stage stage, string name, double width, double height, Action open, double scale = 1, bool isWhole = false)
    {
        var path = PathOf(name);
        if (!IsWanted(path))
        {
            // Later pictures may stand on this one (edit mode).
            Guard(name, open);
            return;
        }

        var missing = Shot(path, () =>
        {
            stage.Resize(width, height, scale);
            open();
            Stage.Pump(350); // pages that ask the collector or Windows first
            return stage;
        }, isWhole);
        if (missing > 4)
        {
            Shot(PathOf(name + "-whole"), () =>
            {
                stage.Resize(width, Math.Min(Tallest, height + missing), scale);
                Stage.Pump(200);
                return stage;
            }, false);
        }

        Guard("the size after " + name, () => stage.Resize(width, height, 1));
    }

    /// <summary>A picture of a window or view of its own, made for this and dropped. No size: as the window is.</summary>
    /// <param name="then">What to do with it once it is laid out (scroll a list).</param>
    private void TakeOwn(string name, double? width, double? height, Func<FrameworkElement> make, double scale = 1, int settle = 250, Action<Stage>? then = null)
    {
        var path = PathOf(name);
        if (!IsWanted(path))
        {
            return;
        }

        Stage? stage = null;
        Shot(path, () =>
        {
            stage = new Stage(make());
            stage.Resize(width ?? stage.OwnWidth, height ?? stage.OwnHeight, scale);
            Stage.Pump(settle);
            if (then is not null)
            {
                then(stage);
                Stage.Pump(200);
            }

            return stage;
        }, false);
        Guard("closing " + name, () => stage?.Dispose());
    }

    /// <summary>The picture sent to the cooler, 480 x 480, drawn by the app's own renderer (internal, so by name).</summary>
    private void TakeCooler(Parts parts, DashboardDocumentViewModel dashboard, string name = "cooler-screen")
    {
        var path = PathOf(name);
        if (!IsWanted(path))
        {
            return;
        }

        _report.Begin(path);
        IDisposable? renderer = null;
        try
        {
            var type = typeof(CoolerScreenService).Assembly.GetType("SpaceDeck.App.Services.CoolerScreenRenderer", throwOnError: true)!;
            renderer = (IDisposable)Activator.CreateInstance(type, nonPublic: true)!;
            var render = type.GetMethod("Render")!;
            var notice = IsNew ? parts.Store.StaleText : null; // CoolerScreenService.NoReadings
            object?[] arguments = render.GetParameters().Length == 4 ? [dashboard, 480, 480, notice] : [dashboard, 480, 480];
            render.Invoke(renderer, arguments); // the first one makes the tiles
            Stage.Pump(300);
            var picture = (BitmapSource)render.Invoke(renderer, arguments)!;
            Stage.Save(picture, path);
            if (type.GetField("_outer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(renderer) is FrameworkElement root)
            {
                Inspector.Look(root, _report);
            }

            _report.End(480, 480);
        }
        catch (Exception ex)
        {
            _report.End(ex);
        }
        finally
        {
            Guard("closing the cooler screen", () => renderer?.Dispose());
        }
    }

#if NEW_LOOK
    /// <summary>The ready-made cooler displays as the cooler gets them, and the page that offers them.</summary>
    private void CoolerDisplays(Parts parts, Stage main)
    {
        foreach (var design in PumpDisplays.All)
        {
            TakeOwn("cooler-" + design.Id, 480, 480, () => new PumpDisplayElement { Design = design.Id, Model = PumpDisplaySource.Of(parts.Store, MadeUpPc.Cooler) }, settle: 10);
            foreach (var (state, model) in _situation != "calm" ? [] : new[] { ("normal", ArtModel.Example), ("warning", ArtModel.Warning), ("no-readings", ArtModel.NoReadings) })
            {
                TakeOwn($"cooler-{design.Id}-{state}", 480, 480, () => new PumpDisplayElement { Design = design.Id, Model = model }, settle: 10);
            }
        }

        if (parts.Resolve<CoolerScreenService>().Screens.FirstOrDefault() is { } screen)
        {
            var before = screen.ContentMode;
            Guard("choosing a ready-made display", () => screen.ContentMode = screen.ContentModes.First(m => m.Value == ScreenContentMode.Display));
            Take(main, "1320-screens-cooler-display", 1320, 860, () => parts.Resolve<MainViewModel>().Open("screens/cooler"), isWhole: true);
            var shown = screen.Display;
            Guard("choosing another display and its colors", () => screen.Display = screen.Displays.FirstOrDefault(d => d.Group != shown?.Group) ?? shown);
            Take(main, "1320-screens-cooler-colors", 1320, 860, () => parts.Resolve<MainViewModel>().Open("screens/cooler"), isWhole: true);
            Guard("going back to the first display", () => screen.Display = shown);
            Guard("going back to the dashboard", () => screen.ContentMode = before);
        }
    }
#endif

    /// <returns>With <paramref name="measureRest"/>: how much of the page is still below its lower edge.</returns>
    private double Shot(string path, Func<Stage> prepare, bool measureRest)
    {
        _report.Begin(path);
        try
        {
            var stage = prepare();
            var picture = stage.Draw();
            Stage.Save(picture, path);
            Inspector.Look(stage.Root, _report);
            _report.End(picture.PixelWidth, picture.PixelHeight);
            return measureRest ? Inspector.Below(stage.Root) : 0;
        }
        catch (Exception ex)
        {
            _report.End(ex);
            return 0;
        }
    }
}

/// <summary>
/// A hidden window (never shown, disabled, no taskbar button) with one view in it: a real presentation source, so views load,
/// bind and find their resources as in the app. For a Window it takes the content out and stands in for the rest.
/// </summary>
internal sealed class Stage : IDisposable
{
    private readonly Canvas _floor = new(); // gives the view any size, whatever the hidden window's is
    private readonly HwndSource _source;
    private readonly Window? _window;
    private double _scale = 1;

    public Stage(FrameworkElement view)
    {
        if (view is Window window)
        {
            _window = window;
            var content = (UIElement)window.Content;
            window.Content = null;
            if (window is not SidebarWindow)
            {
                // WPF's Fluent theme dresses a window when it gets its handle. Still never shown. Not the sidebar: with a handle
                // it registers with Windows as a bar at the screen's edge.
                new WindowInteropHelper(window).EnsureHandle();
            }

            Root = new Border { Child = content, Resources = window.Resources, DataContext = window.DataContext };
            if (NameScope.GetNameScope(window) is { } names)
            {
                NameScope.SetNameScope(Root, names); // for ElementName bindings
            }

            Follow(Border.BackgroundProperty, Control.BackgroundProperty);
            Follow(TextElement.ForegroundProperty, Control.ForegroundProperty);
            Follow(TextElement.FontFamilyProperty, Control.FontFamilyProperty);
            Follow(TextElement.FontSizeProperty, Control.FontSizeProperty);
            Follow(TextElement.FontWeightProperty, Control.FontWeightProperty);
            void Follow(DependencyProperty mine, DependencyProperty its) =>
                Root.SetBinding(mine, new Binding { Source = window, Path = new PropertyPath(its), Mode = BindingMode.OneWay });
        }
        else
        {
            Root = new Border { Child = view };
            Root.SetResourceReference(Border.BackgroundProperty, "Skin.Background");
            Root.SetResourceReference(TextElement.ForegroundProperty, "Skin.Text");
            Root.SetResourceReference(TextElement.FontFamilyProperty, "Skin.Font.Body");
        }

        const int popup = unchecked((int)0x80000000);
        const int disabled = 0x08000000; // it can't take the keyboard from whatever is in front
        const int toolWindow = 0x00000080;
        const int noActivate = 0x08000000;
        _floor.Children.Add(Root);
        _source = new HwndSource(new HwndSourceParameters("SpaceDeck pictures")
        {
            WindowStyle = popup | disabled, // without WS_VISIBLE it is never on screen
            ExtendedWindowStyle = toolWindow | noActivate,
            PositionX = -32000,
            PositionY = -32000,
            Width = 16,
            Height = 16,
        })
        {
            RootVisual = _floor,
        };
    }

    public Border Root { get; }

    /// <summary>The window's inside at the size it opens with (Windows 11 takes 16 and 39 for the frame).</summary>
    public double OwnWidth => _window is { Width: > 0 } w ? w.Width - 16 : 800;

    /// <inheritdoc cref="OwnWidth"/>
    public double OwnHeight => _window is { SizeToContent: SizeToContent.Manual, Height: > 0 } w ? w.Height - 39 : double.NaN;

    /// <summary>
    /// After a change of the skin: WPF tells only an application's windows about new application resources, and this isn't
    /// one. Parts of the view kept the colors of the skin before. A dictionary that comes and goes here says the same.
    /// </summary>
    public void TakeSkin()
    {
        // All in one dictionary around them. WPF looks for its Fluent theme directly among a window's own, takes that for the
        // window's theme and puts in a copy that stays, with the accent of the moment: from Nord to High contrast check boxes
        // stayed blue. The app itself never does this.
        var all = new ResourceDictionary();
        foreach (var layer in Application.Current.Resources.MergedDictionaries)
        {
            all.MergedDictionaries.Add(layer);
        }

        // What the skin sets beside its dictionaries: the accent of WPF's own controls (check boxes kept the skin before's),
        // an own accent, and what "Ui.*" means in the classic look.
        var application = Application.Current.Resources;
        foreach (var key in application.Keys.Cast<object>().ToList())
        {
            all[key] = application[key];
        }

        Root.Resources.MergedDictionaries.Add(all);
        Root.Resources.MergedDictionaries.Remove(all);
    }

    public void Resize(double width, double height, double scale)
    {
        // The scaling of the monitor it would be on, not of the PC's own.
        _scale = scale;
        if (Math.Abs(VisualTreeHelper.GetDpi(_floor).DpiScaleX - scale) > 0.001)
        {
            VisualTreeHelper.SetRootDpi(_floor, new DpiScale(scale, scale));
        }

        Root.Width = width;
        Root.Height = height;
        _floor.UpdateLayout();
    }

    public BitmapSource Draw()
    {
        _floor.UpdateLayout();
        if (Root.ActualWidth < 1 || Root.ActualHeight < 1)
        {
            throw new InvalidOperationException("The view has no size: nothing to draw.");
        }

        var picture = new RenderTargetBitmap((int)Math.Ceiling(Root.ActualWidth * _scale), (int)Math.Ceiling(Math.Min(6000, Root.ActualHeight) * _scale), 96 * _scale, 96 * _scale, PixelFormats.Pbgra32);
        picture.Render(Root);
        picture.Freeze();
        return picture;
    }

    public static void Save(BitmapSource picture, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    public void Dispose()
    {
        _floor.Children.Clear();
        _source.RootVisual = null;
        _source.Dispose();
        _window?.Close(); // it was never open, but it listens to things until it closes
    }

    /// <summary>Lets the app work for a while, and until it has nothing left to lay out, bind or draw.</summary>
    public static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    public static bool Wait(Func<bool> done, TimeSpan limit)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > limit)
            {
                return false;
            }

            Pump(50);
        }

        return true;
    }
}

#if NEW_LOOK
/// <summary>Finds and scrolls to parts of a view. All of it works without a window on the screen: only layout.</summary>
internal static class Tree
{
    public static IEnumerable<T> Of<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T wanted)
            {
                yield return wanted;
            }

            foreach (var below in Of<T>(child))
            {
                yield return below;
            }
        }
    }

    public static T Above<T>(DependencyObject part)
        where T : DependencyObject
    {
        for (var at = VisualTreeHelper.GetParent(part); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is T wanted)
            {
                return wanted;
            }
        }

        throw new InvalidOperationException($"{part.GetType().Name} isn't in a {typeof(T).Name}.");
    }

    /// <summary>Puts <paramref name="part"/> at the top of the list it is in, <paramref name="above"/> pixels below its edge, as far as the list scrolls.</summary>
    public static ScrollViewer ScrollTo(FrameworkElement part, double above = 0)
    {
        DependencyObject? at = part;
        do
        {
            at = VisualTreeHelper.GetParent(at) ?? throw new InvalidOperationException($"{part.GetType().Name} isn't in a list that scrolls.");
        }
        while (at is not ScrollViewer);

        var viewer = (ScrollViewer)at;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + part.TranslatePoint(default, viewer).Y - above);
        viewer.UpdateLayout();
        return viewer;
    }

    /// <summary>
    /// Scrolls the grouped sensor list in <paramref name="root"/> to a group. Only the rows near the visible ones exist, and the
    /// list guesses the height of the others: so page by page until the group is there, and then once more until it stays.
    /// </summary>
    public static void ShowGroup(DependencyObject root, string name)
    {
        var viewer = Of<ScrollViewer>(root).First(v => v is { IsVisible: true, ScrollableHeight: > 0 } && Of<GroupItem>(v).Any());
        viewer.ScrollToTop();
        viewer.UpdateLayout();
        for (var i = 0; i < 100; i++)
        {
            var from = viewer.VerticalOffset;
            var group = Of<GroupItem>(viewer).FirstOrDefault(g => g.IsVisible && g.DataContext is CollectionViewGroup { Name: string its } && its == name);
            if (group is not null)
            {
                ScrollTo(group);
            }
            else
            {
                viewer.ScrollToVerticalOffset(from + viewer.ViewportHeight);
                viewer.UpdateLayout();
            }

            Stage.Pump(20);
            if (Math.Abs(viewer.VerticalOffset - from) < 1)
            {
                if (group is null)
                {
                    break; // the end of the list
                }

                return;
            }
        }

        throw new InvalidOperationException($"The list has no group \"{name}\", or it doesn't stay in place.");
    }
}
#endif

/// <summary>Reads the drawn texts back out of a view and says which are cut off, shortened, outside their box or on top of each other.</summary>
internal static class Inspector
{
    private static readonly Rect Everywhere = new(-1e6, -1e6, 2e6, 2e6);

    /// <summary>Further left than this is where RulerLabels and RangeChart put what has no room, on purpose.</summary>
    private const double PutAside = -5000;

    /// <param name="Seen">What a scrolled list shows: a text outside it is merely scrolled away.</param>
    /// <param name="Hard">What cuts for good.</param>
    private readonly record struct Limits(Rect Seen, Rect Hard);

    private sealed record Ink(string Text, Rect Box, Visual Owner);

    public static void Look(FrameworkElement root, Report report)
    {
        try
        {
            var found = new List<Ink>();
            Walk(root, root, new Limits(Everywhere, new Rect(0, 0, root.ActualWidth, root.ActualHeight)), found, report);
            Overlaps(found, report);
        }
        catch (Exception ex)
        {
            report.Add(ex); // the picture is there all the same
        }
    }

    /// <summary>How far the page's biggest list still scrolls, in pixels.</summary>
    public static double Below(DependencyObject root)
    {
        double most = 0;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer { IsVisible: true, ActualWidth: > 300, ScrollableHeight: > 0 } viewer)
            {
                var byItem = viewer.CanContentScroll && viewer.ScrollInfoIsByItem();
                most = Math.Max(most, viewer.ScrollableHeight * (byItem ? 32 : 1));
            }

            most = Math.Max(most, Below(child));
        }

        return most;
    }

    /// <summary>A list that counts in rows instead of pixels has a view that is far smaller than itself.</summary>
    private static bool ScrollInfoIsByItem(this ScrollViewer viewer) => viewer.ViewportHeight < viewer.ActualHeight / 4;

    private static void Walk(Visual visual, Visual root, Limits limits, List<Ink> found, Report report)
    {
        if (visual is UIElement { IsVisible: false } or UIElement { Opacity: 0 })
        {
            return;
        }

        var toRoot = ReferenceEquals(visual, root) ? Matrix.Identity : visual.TransformToAncestor(root) is Transform t ? t.Value : Matrix.Identity;
        Rect OnRoot(Rect r) => r.IsEmpty ? r : new MatrixTransform(toRoot).TransformBounds(r);

        // Not its ScrollOwner: that is null where the panel does the scrolling (tables and long lists), and their rows waiting
        // outside the view would count as cut off.
        if (visual is ScrollContentPresenter { TemplatedParent: ScrollViewer scroller } presenter)
        {
            var box = OnRoot(new Rect(presenter.RenderSize));
            var across = scroller.ScrollableWidth > 0;
            var tall = new Rect(box.X, Everywhere.Y, box.Width, Everywhere.Height);
            limits = new Limits(
                Rect.Intersect(limits.Seen, across ? box : new Rect(Everywhere.X, box.Y, Everywhere.Width, box.Height)),
                across ? limits.Hard : Rect.Intersect(limits.Hard, tall));
        }
        else if (VisualTreeHelper.GetClip(visual) is { } clip && !ReferenceEquals(visual, root))
        {
            limits = limits with { Hard = Rect.Intersect(limits.Hard, OnRoot(clip.Bounds)) };
        }

        if (limits.Seen.IsEmpty || limits.Hard.IsEmpty)
        {
            return; // closed or scrolled away as a whole
        }

        if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
        {
            Texts(drawing, Matrix.Identity, visual, (text, box) => Judge(text, box, visual, OnRoot(box), limits, found, report));
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
            {
                Walk(child, root, limits, found, report);
            }
        }
    }

    private static void Texts(DrawingGroup group, Matrix matrix, Visual owner, Action<string, Rect> found)
    {
        if (group.Transform is { } own)
        {
            matrix = own.Value * matrix;
        }

        foreach (var drawing in group.Children)
        {
            switch (drawing)
            {
                case DrawingGroup inner:
                    Texts(inner, matrix, owner, found);
                    break;
                case GlyphRunDrawing { GlyphRun: { } run }:
                    var text = run.Characters is { Count: > 0 } characters ? new string([.. characters]) : "";
                    if (!string.IsNullOrWhiteSpace(text) && !drawing.Bounds.IsEmpty)
                    {
                        found(text, new MatrixTransform(matrix).TransformBounds(drawing.Bounds));
                    }

                    break;
            }
        }
    }

    private static void Judge(string text, Rect local, Visual owner, Rect box, Limits limits, List<Ink> found, Report report)
    {
        var seen = limits.Seen;
        seen.Inflate(0.5, 0.5);
        if (!seen.Contains(box))
        {
            return;
        }

        var where = $"[{Place(owner)}] at {box.X:0},{box.Y:0}";
        if (text.EndsWith('…') && owner is TextBlock { TextTrimming: not TextTrimming.None } block && !block.Text.TrimEnd().EndsWith('…'))
        {
            report.Add($"SHORTENED \"{block.Text}\" {where}");
        }

        if (box.Right < PutAside)
        {
            return;
        }

        var visible = Rect.Intersect(box, limits.Hard);
        if (visible.IsEmpty)
        {
            report.Add($"CUT OFF completely: \"{Shown(text)}\" {where}");
            return;
        }

        var lostAcross = box.Width - visible.Width;
        var lostDown = box.Height - visible.Height;
        if (lostAcross > 1 || lostDown > 1)
        {
            report.Add($"CUT OFF \"{Shown(text)}\" by {Math.Max(lostAcross, 0):0} px in width, {Math.Max(lostDown, 0):0} px in height {where}");
        }
        else if (owner is FrameworkElement element && (local.Left < -2 || local.Right > element.RenderSize.Width + 2))
        {
            report.Add($"WIDER THAN ITS BOX \"{Shown(text)}\" by {Math.Max(-local.Left, local.Right - element.RenderSize.Width):0} px {where}");
        }

        found.Add(new Ink(text, visible, owner));
    }

    private static void Overlaps(List<Ink> found, Report report)
    {
        var told = new HashSet<(Visual, Visual)>();
        for (var i = 0; i < found.Count; i++)
        {
            for (var j = i + 1; j < found.Count; j++)
            {
                var (a, b) = (found[i], found[j]);
                if (ReferenceEquals(a.Owner, b.Owner) || !a.Box.IntersectsWith(b.Box))
                {
                    continue;
                }

                var both = Rect.Intersect(a.Box, b.Box);
                if (both is { Width: > 2, Height: > 2 } && told.Add((a.Owner, b.Owner)))
                {
                    report.Add($"OVERLAP \"{Shown(a.Text)}\" and \"{Shown(b.Text)}\" by {both.Width:0} x {both.Height:0} px [{Place(a.Owner)}] at {both.X:0},{both.Y:0}");
                }
            }
        }
    }

    /// <summary>An icon font's signs mean nothing in a text file.</summary>
    private static string Shown(string text) =>
        string.Concat(text.Select(c => char.IsBetween(c, '\uE000', '\uF8FF') ? $"(icon {(int)c:X4})" : c.ToString()));

    /// <summary>"TextBlock in SettingsLookView": enough to find it in the XAML.</summary>
    private static string Place(DependencyObject visual)
    {
        var name = visual is FrameworkElement { Name.Length: > 0 } named ? $"{visual.GetType().Name} {named.Name}" : visual.GetType().Name;
        for (var at = VisualTreeHelper.GetParent(visual); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is UserControl)
            {
                return $"{name} in {at.GetType().Name}";
            }
        }

        return name;
    }
}

/// <summary>
/// One job's part of the report, written line by line so that a crash loses nothing. Also listens to what WPF would only tell
/// a debugger: binding errors and resources that aren't there.
/// </summary>
internal sealed class Report : TraceListener
{
    private const string PartsFolder = "report-parts";

    private readonly string _output;
    private readonly string _job;
    private readonly StreamWriter _file;
    private readonly Dictionary<string, int> _lines = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly Stopwatch _watch = new();
    private string _picture = "";
    private string _start = "";

    public Report(string output, string job)
    {
        _output = output;
        _job = job;
        Directory.CreateDirectory(Path.Combine(output, PartsFolder));
        _file = new StreamWriter(PartOf(output, job), append: false) { AutoFlush = true };
        PresentationTraceSources.Refresh(); // without a debugger WPF says nothing unless asked
        foreach (var source in new[] { PresentationTraceSources.DataBindingSource, PresentationTraceSources.ResourceDictionarySource })
        {
            source.Switch.Level = source == PresentationTraceSources.DataBindingSource ? SourceLevels.Error : SourceLevels.Warning;
            source.Listeners.Add(this);
        }
    }

    private static string PartOf(string output, string job) => Path.Combine(output, PartsFolder, job + ".txt");

    public override void Write(string? message) => _start += message;

    public override void WriteLine(string? message)
    {
        var line = _start + message;
        _start = "";
        if (line.Contains("Resource not found", StringComparison.Ordinal))
        {
            var missing = Regex.Match(line, "ResourceKey='(?<key>[^']*)'") is { Success: true } key ? key.Groups["key"].Value : line;
            if (missing != "Ui.SettingRow" || !_job.StartsWith("classic-", StringComparison.Ordinal)) // a Border without a style there, on purpose (SkinManager.ClassicStyles)
            {
                Add("MISSING RESOURCE " + missing);
            }
        }
        else if (line.Contains(" Error", StringComparison.Ordinal))
        {
            // Without the object numbers, so that the same mistake is the same line.
            Add("BINDING " + Regex.Replace(line, @"\(HashCode=\d+\)", ""));
        }
    }

    public void Add(string line)
    {
        lock (_gate)
        {
            line = line.ReplaceLineEndings(" ");
            _lines[line] = _lines.GetValueOrDefault(line) + 1;
        }
    }

    public void Add(Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: { } inner })
        {
            exception = inner;
        }

        var cause = exception.InnerException is { } reason ? $" <- {reason.GetType().Name}: {reason.Message}" : "";
        var at = string.Join(" < ", (exception.InnerException?.StackTrace ?? exception.StackTrace ?? "").Split('\n').Select(l => l.Trim())
            .Where(l => l.Contains("SpaceDeck", StringComparison.Ordinal)).Take(4));
        Add($"EXCEPTION {exception.GetType().Name}: {exception.Message}{cause} {at}");
    }

    public void Begin(string path)
    {
        _picture = Path.GetRelativePath(_output, path).Replace('\\', '/');
        _file.WriteLine($"... {_picture}"); // the last one of these is where it hung
        _watch.Restart();
        lock (_gate)
        {
            _lines.Clear();
        }
    }

    public void End(int width, int height) => Close($"{width} x {height}");

    public void End(Exception exception)
    {
        Add(exception);
        Close("NO PICTURE");
    }

    /// <summary>What came up before the first picture.</summary>
    public void Startup(string what = "starting")
    {
        _picture = $"({_job}: {what})";
        Close("");
        lock (_gate)
        {
            _lines.Clear();
        }
    }

    public void Failed(string what, Exception exception)
    {
        _picture = $"({_job}: {what})";
        Add(exception);
        Close("FAILED");
    }

    private void Close(string result)
    {
        lock (_gate)
        {
            _file.WriteLine($"== {_picture}  {result}  {_watch.ElapsedMilliseconds} ms{(_lines.Count == 0 ? "  ok" : "")}");
            foreach (var (line, count) in _lines)
            {
                _file.WriteLine($"   {line}{(count > 1 ? $"  (x{count})" : "")}");
            }
        }

        Console.WriteLine($"{_picture}  {result}{(_lines.Count == 0 ? "" : $"  {_lines.Count} remarks")}");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _file.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>All parts in one file: first every different problem with how many pictures have it, then picture by picture.</summary>
    public static (int Pictures, int Problems) Combine(string output, IEnumerable<string> jobs, string path, IReadOnlyList<string> failures, TimeSpan took)
    {
        var pictures = 0;
        var problems = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var details = new StringBuilder();
        foreach (var part in jobs.Select(j => PartOf(output, j)).Where(File.Exists))
        {
            var picture = "";
            foreach (var line in File.ReadLines(part))
            {
                if (line.StartsWith("... ", StringComparison.Ordinal))
                {
                    continue;
                }

                details.AppendLine(line);
                if (line.StartsWith("== ", StringComparison.Ordinal))
                {
                    picture = line[3..].Split("  ")[0];
                    pictures += picture.EndsWith(".png", StringComparison.Ordinal) && !line.Contains("NO PICTURE", StringComparison.Ordinal) ? 1 : 0;
                }
                else
                {
                    // Without the place and the count: the same problem in another size.
                    var same = Regex.Replace(Regex.Replace(line.Trim(), @"  \(x\d+\)$", ""), @" at -?\d+,-?\d+$| by \d+ (px|x \d+ px)", "");
                    (problems.TryGetValue(same, out var where) ? where : problems[same] = []).Add(picture);
                }
            }
        }

        using var file = new StreamWriter(path);
        file.WriteLine($"SpaceDeck {typeof(AppSettings).Assembly.GetName().Version?.ToString(3)}, {DateTime.Now:yyyy-MM-dd HH:mm}, {pictures} pictures in {took:m\\:ss} minutes");
        foreach (var failure in failures)
        {
            file.WriteLine($"FAILED {failure}");
        }

        file.WriteLine($"\n{problems.Count} DIFFERENT PROBLEMS (number of pictures, the problem, the first picture)\n");
        foreach (var (problem, where) in problems.OrderBy(p => p.Key.Split(' ')[0], StringComparer.Ordinal).ThenByDescending(p => p.Value.Count))
        {
            file.WriteLine($"{where.Count,4}  {problem}\n      {where[0]}");
        }

        file.WriteLine("\nPICTURE BY PICTURE\n");
        file.Write(details);
        return (pictures, problems.Count);
    }
}

/// <summary>Which pictures of two folders differ (the classic look of two versions), and where.</summary>
internal static class Compare
{
    public static int Folders(string first, string second)
    {
        var differ = 0;
        using var file = new StreamWriter(Path.Combine(first, "compare.txt"));
        void Say(string line)
        {
            Console.WriteLine(line);
            file.WriteLine(line);
        }

        Say($"{Path.GetFullPath(first)}\n{Path.GetFullPath(second)}\nClocks and \"last update\" times always differ.\n");
        foreach (var path in Directory.EnumerateFiles(first, "*.png", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetRelativePath(first, path);
            var other = Path.Combine(second, name);
            if (!File.Exists(other))
            {
                Say($"only in the first   {name}");
                continue;
            }

            try
            {
                var (a, b) = (Read(path), Read(other));
                if (a.Width != b.Width || a.Height != b.Height)
                {
                    differ++;
                    Say($"DIFFERENT SIZE      {name}: {a.Width} x {a.Height}, {b.Width} x {b.Height}");
                    continue;
                }

                int count = 0, left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;
                for (var i = 0; i < a.Pixels.Length; i += 4)
                {
                    if (Math.Abs(a.Pixels[i] - b.Pixels[i]) + Math.Abs(a.Pixels[i + 1] - b.Pixels[i + 1]) + Math.Abs(a.Pixels[i + 2] - b.Pixels[i + 2]) <= 6)
                    {
                        continue;
                    }

                    count++;
                    var (x, y) = (i / 4 % a.Width, i / 4 / a.Width);
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                }

                differ += count > 0 ? 1 : 0;
                Say(count == 0 ? $"same                {name}" : $"DIFFERENT           {name}: {count} pixels between {left},{top} and {right},{bottom}");
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException)
            {
                Say($"can't be read       {name}: {ex.Message}");
            }
        }

        Say($"\n{differ} pictures differ.");
        return 0;
    }

    private static (int Width, int Height, byte[] Pixels) Read(string path)
    {
        using var file = File.OpenRead(path);
        var picture = new FormatConvertedBitmap(BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return (picture.PixelWidth, picture.PixelHeight, pixels);
    }
}

/// <summary>
/// The app's services and view models, made as App.xaml.cs makes them, with made-up settings. Each class is made with what its
/// constructor asks for, so this needs no list that has to follow the app's.
/// </summary>
internal sealed class Parts
{
    private readonly Dictionary<Type, object> _made = [];

    public Parts(string folder, bool newLook, FakeCollector pc)
    {
        Settings = MakeSettings(folder, newLook);
        Client = new CollectorClient(pc.PipeName);
        Client.TrustServerProcess(Environment.ProcessId);
        _made[typeof(AppSettings)] = Settings;
        _made[typeof(CollectorClient)] = Client;
        _made[typeof(TrayService)] = QuietTray();

        var names = Resolve<SensorCustomizationService>();
        if (!ReportPc.IsOn)
        {
            names.Set("lhm:/lpc/nct6687d/0/fan/0", new SensorOverride { Name = "Dongle Power" });
        }

        var repository = new DashboardRepository(Path.Combine(folder, "dashboards"));
        _made[typeof(DashboardRepository)] = repository;
        if (!ReportPc.IsOn) // else the app makes Main by itself, as on a first start
        {
            foreach (var dashboard in MadeUpPc.Dashboards())
            {
                repository.Save(dashboard);
            }

            MakeRecordings();
        }

        Store = Resolve<SensorStore>();
        FanScale.Initialize(Settings, Resolve<FanProfileService>(), id => Store.SensorsById.GetValueOrDefault(id));
        PowerScale.Initialize(Settings);
        BarPeakScale.Initialize(Settings);
        BarLearning.Attach(Store);
#if NEW_LOOK
        ReadingStates.Attach(Store);
#endif
        Resolve<AlertService>();

        // What these two say once they run, which they never do here: in the words of GlobalHotkeyService and AutomationService.
        var hotkeys = Resolve<GlobalHotkeyService>();
        hotkeys.Status = $"{Settings.OverlayHotkey} shows/hides dashboard windows from anywhere.";
        hotkeys.ClickThroughStatus = $"{Settings.ClickThroughHotkey} turns click-through on/off for dashboard windows.";
        var automation = Resolve<AutomationService>();
        automation.StatusText = $"Using {Settings.LastFanProfile} · No rule active";
        automation.LastSwitchText = $"Switched to {Settings.LastFanProfile} at {DateTime.Now.AddHours(-GameEndedHoursAgo):t} — No rule active";
        // Not TrayReadout, hotkeys, automation, the phone page's server, updates or the sidebar service's window.
    }

    /// <summary>When the game of the first recording (<see cref="MakeRecordings"/>) and its rule ended.</summary>
    private const double GameEndedHoursAgo = 5.2;

    public AppSettings Settings { get; }

    public CollectorClient Client { get; }

    public SensorStore Store { get; }

    public T Resolve<T>()
        where T : class => (T)Resolve(typeof(T));

    private object Resolve(Type type)
    {
        if (_made.TryGetValue(type, out var made))
        {
            return made;
        }

        var constructor = type.GetConstructors().MaxBy(c => c.GetParameters().Length) ?? throw new InvalidOperationException($"{type.Name} can't be made: no public constructor.");
        try
        {
            return _made[type] = constructor.Invoke([.. constructor.GetParameters().Select(p =>
                p.HasDefaultValue && p.ParameterType.Assembly != typeof(SensorStore).Assembly ? p.DefaultValue : Resolve(p.ParameterType)) // a clock for tests: not one of the app's services
            ]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
        {
            throw new InvalidOperationException($"{type.Name} couldn't be made: {inner.Message}", inner);
        }
    }

    /// <summary>A TrayService whose icon is never shown: its constructor would put one beside the real SpaceDeck's.</summary>
    private static TrayService QuietTray()
    {
        var tray = (TrayService)RuntimeHelpers.GetUninitializedObject(typeof(TrayService));
        var icon = typeof(TrayService).GetField("_icon", BindingFlags.Instance | BindingFlags.NonPublic)!;
        icon.SetValue(tray, Activator.CreateInstance(icon.FieldType)); // hidden until told otherwise; a hidden one shows no notifications
        return tray;
    }

    private static AppSettings MakeSettings(string folder, bool newLook)
    {
        var fanControl = Path.Combine(folder, "FanControl");
        Directory.CreateDirectory(Path.Combine(fanControl, "Configurations"));
        File.WriteAllText(Path.Combine(fanControl, "FanControl.exe"), ""); // only its place counts; nothing here switches a profile
        foreach (var profile in new[] { "Full speed", "Quiet", "Smooth Ramps" })
        {
            File.WriteAllText(Path.Combine(fanControl, "Configurations", profile + ".json"), "{ \"Main\": {} }");
        }

        File.WriteAllText(Path.Combine(fanControl, "Configurations", "CACHE"), "{ \"CurrentConfigFileName\": \"Smooth Ramps.json\" }");
        var settings = new AppSettings
        {
            FanControlExePath = Path.Combine(fanControl, "FanControl.exe"),
            LastFanProfile = "Smooth Ramps",
            LastPage = "overview",
            LastDashboard = "main",
            ClockFormat = "12",
            HistorySensors = [MadeUpPc.CpuPackage, MadeUpPc.GpuCore, MadeUpPc.HotSpot],
            HistoryWindowSeconds = 900,
            CloseToTray = true,
            PeakLearning = 1,
            CoolerScreens = [new CoolerScreenSettings { HardwareId = MadeUpPc.Cooler, Enabled = true, DashboardId = "cooler", IntervalSeconds = CoolerScreenSettings.MaxIntervalSeconds }],
            CalculatedSensors =
            [
                new CalculatedSensor
                {
                    Id = "both", Name = "CPU and GPU power", Operation = CalcOperation.Sum, Kind = SensorKind.Power, Unit = "W",
                    Inputs = ["lhm:/intelcpu/0/power/0", "lhm:/gpu-nvidia/0/power/0"],
                },
            ],
        };
#if NEW_LOOK
        settings.NewLook = newLook;
#endif
        settings.Automation.Alerts.CriticalSound = false; // no beeps on the owner's PC
        if (ReportPc.IsOn)
        {
            // As after a first start: nothing learned, nothing chosen.
            settings.HistorySensors = [];
            settings.CalculatedSensors = [];
            settings.CoolerScreens = ReportPc.HasCooler ? settings.CoolerScreens : [];
            settings.Sidebar.Enabled = true;
            settings.Sidebar.DashboardId = "sidebar";
            Appearance.Set(settings.UiScale, settings.ClockFormat);
            return settings;
        }

        settings.PowerMaxWatts["lhm:/intelcpu/0/power/0"] = 172;
        settings.PowerMaxWatts["lhm:/gpu-nvidia/0/power/0"] = 287;
        foreach (var (fan, rpm) in new[] { (0, 1500f), (1, 3620f), (2, 1700f), (3, 1700f), (4, 1700f), (6, 1817f), (7, 1700f) })
        {
            settings.FanFullRpm[$"lhm:/lpc/nct6687d/0/fan/{fan}"] = rpm;
        }

        settings.FanFullRpm["lhm:/gpu-nvidia/0/fan/1"] = settings.FanFullRpm["lhm:/gpu-nvidia/0/fan/2"] = 2700;
        settings.FanMaxRpm[MadeUpPc.Cooler + "/pump/fan"] = 2935; // learned long ago, not in the few seconds before "stopped"
        settings.BarPeaks["lhm:/lpc/nct6687d/0/voltage/6"] = 1.36f;
#if NEW_LOOK
        settings.BarLows["lhm:/lpc/nct6687d/0/voltage/6"] = 0.72f;
#endif
        settings.BarPeaks["lhm:/gpu-nvidia/0/clock/0"] = 2055;
        settings.BarPeaks["lhm:/gpu-nvidia/0/clock/4"] = 7000;
        settings.Remote.Pin = "123456";
        settings.Ntfy.Topic = "spacedeck-0123456789abcdef";
        settings.Sidebar.Enabled = true; // for the settings page; nothing opens it
        settings.Sidebar.DashboardId = "sidebar";
        settings.DashboardWindows["more"] = new DashboardWindowState { HasPosition = true, Left = 100, Top = 100 };
        settings.Automation.Enabled = true;
        settings.Automation.Alerts.CriticalSound = false; // no beeps on the owner's PC
        settings.Automation.Rules =
        [
            new AutomationRule { Id = "game", Name = "Dwarf Fortress", Trigger = TriggerKind.Process, Processes = ["dwarfort"], Profile = "Full speed", Record = true },
            new AutomationRule { Id = "hot", Name = "GPU hot spot", Trigger = TriggerKind.SensorAbove, SensorId = MadeUpPc.HotSpot, Threshold = 95, Profile = "Full speed" },
            new AutomationRule { Id = "night", Name = "Night", Trigger = TriggerKind.TimeOfDay, From = "23:00", To = "07:00", Profile = "Quiet", Enabled = false },
        ];
        Appearance.Set(settings.UiScale, settings.ClockFormat);
        return settings;
    }

    private static void MakeRecordings()
    {
        Directory.CreateDirectory(RecordingService.Directory);
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } }; // as RecordingService writes them
        // Counted back from now: at a fixed time of day the longer one would end in the future just after midnight.
        foreach (var (number, name, endedHoursAgo, minutes, hot) in new[] { (1, "Dwarf Fortress, 6 copies", GameEndedHoursAgo, 412, 96.0), (2, "Recording", 66.4, 25, 81.0) })
        {
            var end = DateTimeOffset.Now.AddHours(-endedHoursAgo);
            var summary = new RecordingSummary
            {
                Name = name,
                Start = end.AddMinutes(-minutes),
                End = end,
                Samples = minutes * 60,
                Automatic = number == 1,
                CsvFile = $"recording-{number}.csv",
                Sensors =
                [
                    new(MadeUpPc.CpuPackage, "CPU Package", MadeUpPc.CpuName, SensorKind.Temperature, "°C", 38, 66.4, 84, 0, 0),
                    new(MadeUpPc.HotSpot, "GPU Hot Spot", MadeUpPc.GpuName, SensorKind.Temperature, "°C", 41, 86.1, hot, hot > 95 ? 74 : 0, 0),
                    new(MadeUpPc.Pump, "Board pump", MadeUpPc.BoardChip, SensorKind.Fan, "RPM", 2890, 2911, 2935, 0, 0, "Pump Fan"),
                ],
            };
            File.WriteAllText(Path.Combine(RecordingService.Directory, summary.CsvFile), "");
            File.WriteAllText(Path.Combine(RecordingService.Directory, $"recording-{number}.summary.json"), JsonSerializer.Serialize(summary, options));
        }
    }
}

/// <summary>A PC like the owner's: names and ids as LibreHardwareMonitor and the Lian Li plugin give them, values as on the design sheet.</summary>
internal static class MadeUpPc
{
    public const string CpuName = "Intel Core i9-14900K";
    public const string GpuName = "NVIDIA GeForce RTX 3060 Ti";
    public const string BoardChip = "Nuvoton NCT6687D";
    public const string Cpu = "lhm:/intelcpu/0";
    public const string Gpu = "lhm:/gpu-nvidia/0";
    public const string OtherGpu = "lhm:/gpu-nvidia/1";
    public const string Chip = "lhm:/lpc/nct6687d/0";
    public const string Cooler = "lianli:/LianLi/0";
    public const string CpuPackage = Cpu + "/temperature/0";
    public const string GpuCore = Gpu + "/temperature/0";
    public const string HotSpot = Gpu + "/temperature/2";
    public const string Pump = Chip + "/fan/1";
    public const string Coolant = Cooler + "/coolant/temp";
    public const string CpuLoad = Cpu + "/load/0";
    public const string CpuPower = Cpu + "/power/0";

    /// <summary>System Fan #2, driven at 100 % at full load.</summary>
    public const string FullFan = Chip + "/fan/3";

    /// <param name="Wobble">How far it moves in the history; the value now is always <paramref name="Value"/>.</param>
    /// <param name="Trouble">The value when something is wrong; NaN = no reading.</param>
    public sealed record Sensor(SensorInfo Info, float Value, float Low, float Peak, float Wobble, float Trouble);

    public static IReadOnlyList<HardwareInfo> Hardware { get; } =
    [
        new("lhm:/motherboard", "MSI PRO Z790-A WIFI (MS-7E07)", HardwareKind.Motherboard, null, "lhm"),
        new(Chip, BoardChip, HardwareKind.SuperIo, "lhm:/motherboard", "lhm"),
        new(Cpu, CpuName, HardwareKind.Cpu, null, "lhm"),
        new("lhm:/ram", "Total Memory", HardwareKind.Memory, null, "lhm"),
        new("lhm:/memory/dimm/1", "G.Skill DDR5 - #1", HardwareKind.Memory, null, "lhm"),
        new("lhm:/memory/dimm/3", "G.Skill DDR5 - #3", HardwareKind.Memory, null, "lhm"),
        new(Gpu, GpuName, HardwareKind.Gpu, null, "lhm"),
        new("lhm:/nvme/0", "Samsung SSD 990 PRO 2TB", HardwareKind.Storage, null, "lhm"),
        new("lhm:/nvme/1", "WD_BLACK SN850X 4000GB", HardwareKind.Storage, null, "lhm"),
        new("lhm:/nic/1", "Ethernet", HardwareKind.Network, null, "lhm"),
        new(Cooler, "Lian Li GA II LCD", HardwareKind.Cooler, null, "lianli", new ScreenInfo(480, 480)),
    ];

    /// <summary>Only there once it is added in "gone".</summary>
    public static HardwareInfo OtherCard { get; } = new(OtherGpu, "NVIDIA GeForce GTX 1650", HardwareKind.Gpu, null, "lhm");

    public static IReadOnlyList<Sensor> Sensors { get; } = [.. All()];

    /// <summary>The value when processor and graphics card do all they can and a fan is driven at 100 %. Nothing is wrong then.</summary>
    public static float Full(Sensor sensor) => sensor.Info.Id switch
    {
        FullFan => 1690, // of 1,700
        Chip + "/control/3" => 100,
        CpuPower or Cpu + "/power/1" => sensor.Peak,
        var id when id.StartsWith(Cpu + "/load/", StringComparison.Ordinal) => 100,
        _ => sensor.Value,
    };

#if NEW_LOOK
    /// <summary>Alerts of earlier days in "trouble", for the marks on History: the readings then were as high (FakeCollector.Past).</summary>
    public static IReadOnlyList<(string Id, double HoursAgo, double Hours, float Value, float Limit, AlertLevel Level)> EarlierAlerts { get; } =
    [
        (CpuPackage, 12.2 * 24, 1.6, 98, 95, AlertLevel.Critical),
        (HotSpot, 4.2, 0.2, 97, 95, AlertLevel.Warning),
    ];

    public static void RememberAlerts(AlertService alerts)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (id, hoursAgo, hours, value, limit, level) in EarlierAlerts)
        {
            var info = Sensors.First(s => s.Info.Id == id).Info;
            var group = Hardware.First(h => h.Id == info.HardwareId).Name;
            alerts.Past.Append(new PastAlertEvent(now.AddHours(-hoursAgo).ToUnixTimeMilliseconds(), id, info.Name, group, AlertLevel.Normal, level, "", info.Kind, value, limit));
            alerts.Past.Append(new PastAlertEvent(now.AddHours(hours - hoursAgo).ToUnixTimeMilliseconds(), id, info.Name, group, level, AlertLevel.Normal, ""));
        }
    }
#endif

    private static IEnumerable<Sensor> All()
    {
        static Sensor S(string hardware, string path, string name, SensorKind kind, double value, double low, double peak, double wobble = 0, double? trouble = null)
        {
            var unit = kind switch
            {
                SensorKind.Temperature => "°C",
                SensorKind.Load or SensorKind.Control or SensorKind.Level => "%",
                SensorKind.Power => "W",
                SensorKind.Clock => "MHz",
                SensorKind.Voltage => "V",
                SensorKind.Fan => "RPM",
                SensorKind.Data => "GB",
                SensorKind.SmallData => "MB",
                SensorKind.Throughput => "B/s",
                _ => "",
            };
            return new Sensor(new SensorInfo($"{hardware}/{path}", hardware, name, kind, unit, hardware.Split(':')[0], kind == SensorKind.Voltage ? VoltageRails.InferNominal(name) : null),
                (float)value, (float)low, (float)peak, (float)wobble, (float)(trouble ?? value));
        }

        // Board chip
        (string Name, double Value, double Trouble)[] rails =
            [("+12V", 12.10, 11.28), ("+5V", 5.03, 5.03), ("+3.3V", 3.31, 3.31), ("VSB", 3.35, 3.35), ("AVSB", 3.35, 3.35), ("CMOS Battery", 3.16, 3.16), ("Vcore", 1.234, 1.234)];
        for (var i = 0; i < rails.Length; i++)
        {
            yield return S(Chip, $"voltage/{i}", rails[i].Name, SensorKind.Voltage, rails[i].Value, rails[i].Trouble * 0.99, rails[i].Value * 1.01, 0.01, rails[i].Trouble);
        }

        (string Name, double Value)[] board = [("CPU", 67), ("System", 36), ("VRM MOS", 58), ("PCH", 52), ("CPU Socket", 49), ("PCIe x1", 38), ("M2_1", 44)];
        for (var i = 0; i < board.Length; i++)
        {
            yield return S(Chip, $"temperature/{i}", board[i].Name, SensorKind.Temperature, board[i].Value, 28, board[i].Value + 5, 1.5);
        }

        (string Name, double Value, double Duty)[] fans =
        [
            ("CPU Fan", 1000, 60), ("Pump Fan", 2910, 80), ("System Fan #1", 0, 0), ("System Fan #2", 1120, 55), ("System Fan #3", 1085, 55),
            ("System Fan #4", 0, 0), ("System Fan #5", 1130, 55), ("System Fan #6", 980, 50),
        ];
        for (var i = 0; i < fans.Length; i++)
        {
            yield return S(Chip, $"fan/{i}", fans[i].Name, SensorKind.Fan, fans[i].Value, fans[i].Value * 0.7, fans[i].Value * 1.05, fans[i].Value * 0.01);
            yield return S(Chip, $"control/{i}", fans[i].Name, SensorKind.Control, fans[i].Duty, 0, 100);
        }

        // Processor: 8 P-cores and 16 E-cores
        int[] pCores = [56, 61, 66, 58, 63, 68, 60, 65];
        int[] pClocks = [5400, 5400, 5500, 5300, 5400, 5400, 5300, 5500];
        int[] eCores = [52, 59, 57, 55, 53, 60, 58, 56, 54, 52, 59, 57, 55, 53, 60, 58];
        yield return S(Cpu, "load/0", "CPU Total", SensorKind.Load, 34, 3, 91, 6);
        yield return S(Cpu, "load/1", "CPU Core Max", SensorKind.Load, 88, 9, 100, 8);
        for (var i = 0; i < 24; i++)
        {
            for (var thread = 1; thread <= (i < 8 ? 2 : 1); thread++)
            {
                yield return S(Cpu, $"load/{2 + (i < 8 ? (i * 2) + thread - 1 : i + 8)}", i < 8 ? $"CPU Core #{i + 1} Thread #{thread}" : $"CPU Core #{i + 1}",
                    SensorKind.Load, (17 + (i * 29) + (thread * 13)) % 97, 0, 100, 9);
            }
        }

        yield return S(Cpu, "temperature/0", "CPU Package", SensorKind.Temperature, 69, 38, 74, 4, 97);
        for (var i = 0; i < 24; i++)
        {
            var isP = i < 8;
            double value = isP ? pCores[i] : eCores[i - 8];
            var name = isP ? $"P-Core #{i + 1}" : $"E-Core #{i - 7}";
            yield return S(Cpu, $"temperature/{i + 1}", name, SensorKind.Temperature, value, 31, value + 9, 4, i == 4 ? 97 : value);
            yield return S(Cpu, $"temperature/{i + 27}", name + " Distance to TjMax", SensorKind.Temperature, 100 - value, 20, 69);
        }

        yield return S(Cpu, "temperature/25", "Core Max", SensorKind.Temperature, 68, 38, 75, 4, 97);
        yield return S(Cpu, "temperature/26", "Core Average", SensorKind.Temperature, 58, 33, 64, 2);
        for (var i = 0; i < 24; i++)
        {
            yield return S(Cpu, $"clock/{i + 1}", i < 8 ? $"P-Core #{i + 1}" : $"E-Core #{i - 7}", SensorKind.Clock, i < 8 ? pClocks[i] : 4300, 800, i < 8 ? 5700 : 4400, 60);
        }

        yield return S(Cpu, "clock/0", "Bus Speed", SensorKind.Clock, 100, 99.8, 100.1);
        yield return S(Cpu, "power/0", "CPU Package", SensorKind.Power, 95, 12, 172, 14);
        yield return S(Cpu, "power/1", "CPU Cores", SensorKind.Power, 82, 6, 158, 12);
        yield return S(Cpu, "voltage/0", "CPU Core", SensorKind.Voltage, 1.241, 0.72, 1.36, 0.02);

        // Memory
        yield return S("lhm:/ram", "load/0", "Memory", SensorKind.Load, 38, 22, 61, 1);
        yield return S("lhm:/ram", "data/0", "Memory Used", SensorKind.Data, 18.2, 10.4, 29.1, 0.3);
        yield return S("lhm:/ram", "data/1", "Memory Available", SensorKind.Data, 29.6, 18.6, 37.3, 0.3);
        foreach (var (dimm, value) in new[] { (1, 43), (3, 44) })
        {
            yield return S($"lhm:/memory/dimm/{dimm}", "temperature/0", $"DIMM #{dimm}", SensorKind.Temperature, value, 31, value + 3, 0.5);
            yield return S($"lhm:/memory/dimm/{dimm}", "temperature/1", "Thermal Sensor High Limit", SensorKind.Temperature, 55, 55, 55);
            yield return S($"lhm:/memory/dimm/{dimm}", "temperature/2", "Thermal Sensor Critical High Limit", SensorKind.Temperature, 85, 85, 85);
        }

        // Graphics card
        yield return S(Gpu, "temperature/0", "GPU Core", SensorKind.Temperature, 78, 34, 79, 1);
        yield return S(Gpu, "temperature/2", "GPU Hot Spot", SensorKind.Temperature, 88, 41, 90, 1.5, 96);
        yield return S(Gpu, "clock/0", "GPU Core", SensorKind.Clock, 1950, 210, 2055, 15);
        yield return S(Gpu, "clock/4", "GPU Memory", SensorKind.Clock, 7000, 405, 7000);
        yield return S(Gpu, "load/0", "GPU Core", SensorKind.Load, 99, 2, 100, 0.8);
        yield return S(Gpu, "load/1", "GPU Memory Controller", SensorKind.Load, 61, 0, 74, 4);
        yield return S(Gpu, "load/2", "GPU Video Engine", SensorKind.Load, 0, 0, 12);
        yield return S(Gpu, "load/3", "GPU Memory", SensorKind.Load, 62.3, 9, 71, 1, 83);
        yield return S(Gpu, "smalldata/0", "GPU Memory Free", SensorKind.SmallData, 2970, 1300, 7400, 20, 1229);
        yield return S(Gpu, "smalldata/1", "GPU Memory Used", SensorKind.SmallData, 5222, 790, 6100, 20, 6963);
        yield return S(Gpu, "smalldata/2", "GPU Memory Total", SensorKind.SmallData, 8192, 8192, 8192);
        yield return S(Gpu, "power/0", "GPU Package", SensorKind.Power, 197, 14, 231, 6);
        yield return S(Gpu, "fan/1", "GPU Fan 1", SensorKind.Fan, 1620, 0, 1710, 12);
        yield return S(Gpu, "fan/2", "GPU Fan 2", SensorKind.Fan, 1618, 0, 1709, 12);
        yield return S(Gpu, "control/1", "GPU Fan 1", SensorKind.Control, 58, 0, 62);
        yield return S(Gpu, "control/2", "GPU Fan 2", SensorKind.Control, 58, 0, 62);

        // Drives and network
        foreach (var (drive, temperature, used) in new[] { (0, 47, 71.4), (1, 41, 38.2) })
        {
            yield return S($"lhm:/nvme/{drive}", "temperature/0", "Composite Temperature", SensorKind.Temperature, temperature, 33, temperature + 6, 1);
            yield return S($"lhm:/nvme/{drive}", "load/0", "Used Space", SensorKind.Load, used, used - 1, used);
            yield return S($"lhm:/nvme/{drive}", "throughput/0", "Read Rate", SensorKind.Throughput, 5_400_000, 0, 912_000_000, 2_000_000);
            yield return S($"lhm:/nvme/{drive}", "throughput/1", "Write Rate", SensorKind.Throughput, 1_250_000, 0, 488_000_000, 800_000);
        }

        yield return S("lhm:/nic/1", "data/0", "Data Uploaded", SensorKind.Data, 1.8, 0, 1.8);
        yield return S("lhm:/nic/1", "data/1", "Data Downloaded", SensorKind.Data, 14.6, 0, 14.6);
        yield return S("lhm:/nic/1", "throughput/0", "Upload Speed", SensorKind.Throughput, 46_000, 0, 5_100_000, 20_000);
        yield return S("lhm:/nic/1", "throughput/1", "Download Speed", SensorKind.Throughput, 1_310_000, 0, 92_000_000, 400_000);
        yield return S("lhm:/nic/1", "load/0", "Network Utilization", SensorKind.Load, 1.1, 0, 74, 0.5);

        // Cooler
        yield return S(Cooler, "coolant/temp", "Coolant", SensorKind.Temperature, 28, 22, 31, 0.4, double.NaN);
        yield return S(Cooler, "pump/fan", "Pump", SensorKind.Fan, 2910, 2890, 2935, 8, double.NaN);
        yield return S(Cooler, "ch1/fan", "Radiator fans", SensorKind.Fan, 1240, 1200, 1300, 10, double.NaN);
    }

    /// <summary>Main (as SpaceDeck makes it for this PC, which is also what the owner uses), every other kind of tile, the sidebar and the cooler screen.</summary>
    public static IEnumerable<DashboardDocument> Dashboards()
    {
        var items = Sensors.Select(s => new SensorItem(s.Info, Hardware.First(h => h.Id == s.Info.HardwareId).Name, Hardware.First(h => h.Id == s.Info.HardwareId).Kind, new DisplayOptions())).ToList();
        var main = DefaultDashboard.Create(items);
        main.Id = "main";
        yield return main;

        static TileSpec T(WidgetType type, int col, int row, int width, int height, string? title, params string[] sensors) => new()
        {
            Type = type, Col = col, Row = row, ColSpan = width, RowSpan = height, Title = title, Sensors = [.. sensors],
        };
        var text = T(WidgetType.Text, 0, 11, 6, 1, null, CpuPackage, GpuCore);
        text.Text = "CPU {1} · GPU {2}";
        var note = T(WidgetType.Label, 0, 0, 12, 1, "Everything else");
        note.Text = "One tile of each other kind";
        var cores = T(WidgetType.CoreMap, 6, 6, 6, 5, null);
        cores.Metric = "temperature";
        var sidebar = new DashboardDocument { Id = "sidebar", Name = "Sidebar", Order = 2 };
        var row = 0;
        sidebar.Tiles.AddRange(new[]
        {
            Section("cpu", 32, ["name", "core_clock", "core_temp", "temp", "coolant", "load", "power", "vcore"], ["Temperature", "Coolant", "Load", "Power", "Vcore"]),
            Section("gpu", 8, ["name", "temp", "hotspot", "core_clock", "mem_clock", "vram", "load", "power", "fan"],
                ["Temperature", "Hot spot", "Core clock", "Memory clock", "VRAM used", "Load", "Power", "Fan"], Gpu, GpuName),
            Section("memory", 4, ["name", "used", "free", "temps"], ["Used", "Available", "Slot 2", "Slot 4", "Module 1", "Module 2"]),
            Section("motherboard", 5, ["name", "fans"], ["Pump Fan", "System Fan #2", "System Fan #3", "System Fan #5", "System Fan #6"]),
        });
        yield return new DashboardDocument
        {
            Id = "more",
            Name = "Every other tile",
            Order = 1,
            Tiles =
            [
                note,
                T(WidgetType.Gauge, 0, 1, 3, 5, null, Gpu + "/load/0"),
                T(WidgetType.Bar, 3, 1, 3, 2, null, Gpu + "/power/0"),
                T(WidgetType.Bar, 3, 3, 3, 2, "NVIDIA GeForce RTX 3060 Ti hot spot temperature", HotSpot),
                T(WidgetType.Clock, 6, 1, 3, 3, null),
                T(WidgetType.Uptime, 9, 1, 3, 2, null),
                T(WidgetType.BigNumber, 9, 3, 2, 3, "Coolant", Coolant),
                T(WidgetType.List, 0, 6, 6, 5, "Everything hot", CpuPackage, GpuCore, HotSpot, "lhm:/nvme/0/temperature/0", Gpu + "/smalldata/1", Chip + "/fan/5"),
                cores,
                text,
                T(WidgetType.FanProfiles, 6, 11, 6, 2, null),
                T(WidgetType.Throughput, 0, 12, 6, 5, null),
                T(WidgetType.Chart, 6, 13, 6, 6, "Six lines", CpuPackage, GpuCore, HotSpot, Chip + "/temperature/1", Chip + "/temperature/2", Coolant),
            ],
        };
        yield return sidebar;

        var cooler = DefaultDashboard.CreateCoolerScreen(items, Cooler, 480, 480);
        cooler.Id = "cooler";
        cooler.Order = 3;
        yield return cooler;

        TileSpec Section(string kind, int rows, string[] parts, string[] bars, string? hardware = null, string? name = null)
        {
            var tile = T(WidgetType.Section, 0, row, 3, (int)Math.Ceiling((14 + 28 + (rows * 20) + GridLayout.GapPx) / (double)GridLayout.RowPitchPx), null); // Sections.FitRowSpan
            row += tile.RowSpan;
            tile.Section = kind;
            tile.Hardware = hardware;
#if NEW_LOOK
            tile.HardwareName = name;
#else
            _ = name;
#endif
            tile.Rows = [.. parts];
            tile.BarRows = [.. bars];
            tile.BarNumberRows = [.. bars];
            tile.BarStyle = SectionBars.Steps5;
            tile.Accent = 3; // the owner's light blue
            tile.HiddenRows = ["Dongle Power", "System Fan #1", "System Fan #4"];
            tile.Labels = new Dictionary<string, string> { ["Slot 2"] = "DIMM 2", ["Slot 4"] = "DIMM 4", ["Module 1"] = "DIMM 2", ["Module 2"] = "DIMM 4" };
            return tile;
        }
    }

#if NEW_LOOK
    /// <summary>
    /// A group for each part of the PC, with every tile spelled out here: what SpaceDeck itself makes may change, and these
    /// pictures are for the tiles. Null in a group's choices = its defaults.
    /// </summary>
    public static DashboardDocument PartDashboard()
    {
        static TileSpec Tile(WidgetType type, int col, int row, int width, int height, string? title = null, params string[] sensors) => new()
        {
            Type = type, Col = col, Row = row, ColSpan = width, RowSpan = height, Title = title, Sensors = [.. sensors],
        };
        static TileSpec Part(string section, int col, int row, int width, int height)
        {
            var tile = Tile(WidgetType.Section, col, row, width, height);
            tile.Section = section;
            tile.Layout = SectionLayouts.Part;
            if (section == "gpu")
            {
                tile.Hardware = Gpu; // set to the card, so that it can be gone
                tile.HardwareName = GpuName;
            }

            return tile;
        }

        var chart = Tile(WidgetType.Chart, 0, 12, 12, 4, "Temperatures, last hour", CpuPackage, HotSpot);
        chart.WindowSeconds = 3600;
        return new DashboardDocument
        {
            Id = "by-part",
            Name = "Parts",
            Order = 9,
            Tiles =
            [
                Part("cpu", 0, 0, 6, 7), Part("gpu", 6, 0, 6, 7),
                Part("cooling", 0, 7, 4, 5), Part("memory", 4, 7, 4, 5), Part("voltages", 8, 7, 4, 5),
                chart,
                Tile(WidgetType.ActiveWarnings, 0, 16, 5, 2), Tile(WidgetType.ClosestToLimit, 5, 16, 7, 2),
            ],
        };
    }
#endif
}

/// <summary>
/// Another PC, from a hardware report (what "Save hardware report" writes, or an example), read as a replay reads it. Its lowest and
/// highest values are taken too, which a replay leaves out.
/// </summary>
internal static class ReportPc
{
    public const string Situation = "report";

    public static bool IsOn { get; private set; }

    public static bool HasCooler { get; private set; }

    public static IReadOnlyList<string> Arguments { get; private set; } = [];

    public static IReadOnlyList<HardwareInfo> Hardware { get; private set; } = [];

    public static IReadOnlyList<MadeUpPc.Sensor> Sensors { get; private set; } = [];

    public static void Load(string path, bool withCooler)
    {
        var recording = SpaceDeck.Core.Replay.SensorRecording.Load(path);
        var (catalog, values) = (recording.Catalogs[0], recording.Frames[0].Values);
        var range = new Dictionary<string, (float? Low, float? High)>(StringComparer.Ordinal);
        using (var file = JsonDocument.Parse(File.ReadAllText(path)))
        {
            foreach (var hardware in file.RootElement.TryGetProperty("hardware", out var list) ? list.EnumerateArray().ToList() : [])
            {
                foreach (var sensor in hardware.GetProperty("sensors").EnumerateArray())
                {
                    float? Number(string name) => sensor.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetSingle() : null;
                    range[sensor.GetProperty("id").GetString()!] = (Number("min"), Number("max"));
                }
            }
        }

        var sensors = catalog.Sensors.Select((info, i) =>
        {
            var value = values[i] ?? float.NaN;
            var (low, high) = range.GetValueOrDefault(info.Id);
            var wobble = info.Kind switch
            {
                SensorKind.Temperature => 1.2f,
                SensorKind.Load => 4,
                SensorKind.Power or SensorKind.Clock => Math.Abs(value) * 0.03f,
                _ => 0,
            };
            return new MadeUpPc.Sensor(info, value, low ?? value, high ?? value, wobble, value);
        }).ToList();
        var parts = catalog.Hardware.ToList();
        if (withCooler)
        {
            parts.Add(MadeUpPc.Hardware.First(h => h.Id == MadeUpPc.Cooler));
            sensors.AddRange(MadeUpPc.Sensors.Where(s => s.Info.HardwareId == MadeUpPc.Cooler));
        }

        (IsOn, HasCooler, Hardware, Sensors) = (true, withCooler, parts, sensors);
        Arguments = withCooler ? ["--pc", path, "--cooler"] : ["--pc", path];
    }

    /// <summary>The sidebar as "Build a sidebar" makes it when nothing in the dialog is changed, and the cooler's dashboard as the app makes it.</summary>
    public static void AddDashboards(Parts parts)
    {
        var dashboards = parts.Resolve<DashboardViewModel>();
        var builder = new SidebarBuilderViewModel(parts.Store, 3);
        builder.CreateCommand.Execute(null);
        var sidebar = builder.Result ?? throw new InvalidOperationException("No sidebar was made: " + builder.Error);
        sidebar.Id = "sidebar";
        dashboards.AddDashboard(sidebar);
        var cooler = DefaultDashboard.CreateCoolerScreen(parts.Store.Sensors, HasCooler ? MadeUpPc.Cooler : null, 480, 480);
        cooler.Id = "cooler";
        dashboards.AddDashboard(cooler);
        dashboards.Selected = dashboards.Dashboards.First(d => d.Id is not ("sidebar" or "cooler"));
    }
}

/// <summary>Stands in for the collector on a pipe of this process: the catalog, a reading a second, an invented history, and no hardware at all.</summary>
internal sealed class FakeCollector(string situation) : IDisposable
{
    private readonly bool _trouble = situation is "trouble" or "devicestrouble";
    private readonly bool _coolerSilent = situation is "trouble" or "cooler" or "devicestrouble";

    /// <summary>On the Devices dashboard one reading that stopped two minutes ago too: its graph has a beginning and no end.</summary>
    private readonly string? _stopped = situation == "devicestrouble" ? "lhm:/memory/dimm/3/temperature/0" : null;
    private readonly bool _full = situation == "full";
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private volatile NamedPipeServerStream? _pipe;
    private volatile IReadOnlyList<MadeUpPc.Sensor> _sensors = ReportPc.IsOn ? ReportPc.Sensors : MadeUpPc.Sensors;
    private volatile int _version = 1;
    private int _frames;

    /// <summary>Like nobody else's: neither the real collector's nor a replay's.</summary>
    public string PipeName { get; } = $"SpaceDeck-pictures-{Environment.ProcessId}-{Guid.NewGuid():N}";

    public int Frames => Volatile.Read(ref _frames);

    public volatile bool IsPaused;

#if NEW_LOOK
    /// <summary>Not answering for 12 minutes, the pump fine: the restart is offered.</summary>
    public CoolerRestartMessage CoolerSilent { get; } =
        new(CoolerRestartBlock.None, SilentSinceUnixMs: DateTimeOffset.UtcNow.AddMinutes(-12).ToUnixTimeMilliseconds(), PumpRpm: 2910, CpuCelsius: 69, PumpHeader: "Pump Fan");

    /// <summary>What the collector says of this situation's cooler, by the readings it sends: in "trouble" the processor is too hot for a restart.</summary>
    public CoolerRestartMessage CoolerState => _trouble ? CoolerSilent with { Block = CoolerRestartBlock.CpuHot, CpuCelsius = 97 }
        : _coolerSilent ? CoolerSilent : new CoolerRestartMessage(CoolerRestartBlock.Answering);
#endif

    public void Start() => _ = Task.Run(ServeAsync);

    public void Dispose() => _stop.Cancel();

    /// <summary>From here on the collector finds no graphics card.</summary>
    public void RemoveGraphicsCard()
    {
        _sensors = [.. MadeUpPc.Sensors.Where(s => s.Info.HardwareId != MadeUpPc.Gpu)];
        _version++;
        Send(Catalog());
        Send(Sources(hasGraphicsCard: false));
    }

#if NEW_LOOK
    /// <summary>And now it finds another one, with the same kinds of sensors.</summary>
    public void AddOtherGraphicsCard()
    {
        _sensors = [.. _sensors, .. MadeUpPc.Sensors.Where(s => s.Info.HardwareId == MadeUpPc.Gpu)
            .Select(s => s with { Info = s.Info with { Id = MadeUpPc.OtherGpu + s.Info.Id[MadeUpPc.Gpu.Length..], HardwareId = MadeUpPc.OtherGpu } })];
        _version++;
        Send(Catalog());
        Send(Sources());
    }
#endif

    /// <summary>In the collector's own words: PluginBridgeSource.DescribeNotAnswering, and GpuHostSource of a list without a card.</summary>
    private SourceStatusMessage Sources(bool hasGraphicsCard = true) => new(
    [
        new("lhm", SourceStatus.Ok, null),
        new("gpu", SourceStatus.Ok, hasGraphicsCard ? null : "No GPU found. If this PC has one, try \"Restart sensors\" in Diagnostics once its driver is installed."),
        ReportPc.IsOn && !ReportPc.HasCooler ? new("lianli", SourceStatus.DeviceNotFound, null)
            : _coolerSilent ? new("lianli", SourceStatus.Error, "The cooler stopped answering 12 minutes ago. Its temperature and screen are off. Check the pump speed in FanControl.")
            : new("lianli", SourceStatus.Ok, null),
    ]);

    public void Send(IProtocolMessage message) => _ = Task.Run(() => WriteAsync(message));

    private CatalogMessage Catalog()
    {
        var ids = _sensors.Select(s => s.Info.HardwareId).ToHashSet(StringComparer.Ordinal);
        return new CatalogMessage(new SensorCatalog(_version, [.. (ReportPc.IsOn ? ReportPc.Hardware : MadeUpPc.Hardware.Append(MadeUpPc.OtherCard)).Where(h => h.Kind == HardwareKind.Motherboard || ids.Contains(h.Id))], [.. _sensors.Select(s => s.Info)]));
    }

    private async Task ServeAsync()
    {
        try
        {
            // This user only (CurrentUserOnly), and one client: the app parts in this process.
            await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(_stop.Token);
            _pipe = pipe;
            var now = DateTimeOffset.UtcNow;
            var version = typeof(AppSettings).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            await WriteAsync(new HelloMessage(ProtocolInfo.Version, version, 1000));
            await WriteAsync(new CollectorStatusMessage(1000, true, true, true, 3600, IsService: true, IsElevated: true, @"C:\ProgramData\SpaceDeck\collector.json", null,
                now.AddHours(-9).ToUnixTimeMilliseconds(), null, DiskHistory: true, null, CanRestartSensors: true
#if NEW_LOOK
                , HourlyHistory: true
#endif
#if GROUP_SWITCHES // since the version after 0.3.0
                , MemoryTemperaturesEnabled: true, GpuEnabled: true
#endif
                ));
            await WriteAsync(Sources());
            await WriteAsync(Stability(now));
#if NEW_LOOK
            await WriteAsync(CoolerState);
#endif
            await WriteAsync(Catalog());
            await Task.WhenAll(SendValuesAsync(), AnswerAsync(pipe));
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The job is over.
        }
        catch (Exception ex)
        {
            Console.WriteLine($"The made-up collector failed: {ex}");
        }
    }

    private async Task SendValuesAsync()
    {
        for (long sequence = 1; !_stop.IsCancellationRequested; sequence++)
        {
            if (!IsPaused)
            {
                var (sensors, version) = (_sensors, _version);
                await WriteAsync(new ValuesMessage(version, sequence, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    [.. sensors.Select(s => Now(s))], [.. sensors.Select(s => (float?)Math.Min(s.Low, Now(s) ?? s.Low))], [.. sensors.Select(s => (float?)Math.Max(s.Peak, Now(s) ?? s.Peak))]));
                Interlocked.Increment(ref _frames);
            }

            await Task.Delay(1000, _stop.Token);
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe)
    {
        while (await FrameCodec.ReadAsync(pipe, _stop.Token) is { } message)
        {
            // Everything else (settings, cooler pictures, restarts) goes nowhere: there is nothing behind this pipe.
            if (message is HistoryRequest request)
            {
                await WriteAsync(History(request));
            }
        }
    }

    private async Task WriteAsync(IProtocolMessage message)
    {
        await _writing.WaitAsync(_stop.Token);
        try
        {
            if (_pipe is { } pipe)
            {
                await FrameCodec.WriteAsync(pipe, message, _stop.Token);
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    private HistoryResponse History(HistoryRequest request)
    {
        var to = request.ToUnixMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var from = request.FromUnixMs ?? to - (request.WindowSeconds * 1000L);
        var points = request.MaxPoints > 0 ? Math.Min(request.MaxPoints, 600) : 1800;
        var step = Math.Max(1000, (to - from) / points);
        long[] times = [.. Enumerable.Range(0, (int)((to - from) / step)).Select(i => from + ((i + 1) * step))];
#if NEW_LOOK
        // A day or more: the History page asks for whole stored minutes or hours, and takes them for that only at their full times.
        if (request.MaxPoints > 0 && (to - from) / request.MaxPoints is var stored && stored is HistoryPlan.MinuteMs or HourRollup.HourMs && (from + 1) % stored == 0)
        {
            times = [.. Enumerable.Range(0, request.MaxPoints).Select(i => from + 1 + (i * stored))];
        }
#endif
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); // not "to": a long time is asked for piece by piece
        var known = _sensors.ToDictionary(s => s.Info.Id, StringComparer.Ordinal);
        float?[][] Rows(float shift) =>
            [.. request.SensorIds.Select(id => times.Select(t => known.TryGetValue(id, out var s) && Past(s, Math.Max(0, now - t) / 1000.0) is { } v ? v + (shift * s.Wobble) : (float?)null).ToArray())];
        return request.MaxPoints > 0
            ? new HistoryResponse(request.RequestId, times, request.SensorIds, Rows(0), Rows(-1), Rows(1))
            : new HistoryResponse(request.RequestId, times, request.SensorIds, Rows(0));
    }

    private bool IsSilent(MadeUpPc.Sensor sensor) => _coolerSilent && sensor.Info.HardwareId == MadeUpPc.Cooler;

    private float? Now(MadeUpPc.Sensor sensor)
    {
        if (sensor.Info.Id == _stopped)
        {
            return null;
        }

        var value = _trouble || IsSilent(sensor) ? sensor.Trouble : _full ? MadeUpPc.Full(sensor) : sensor.Value;
        return float.IsNaN(value) ? null : value;
    }

    /// <summary>A calm hour, then 40 minutes of gaming until now, and the same every two hours before that. The same in every run.</summary>
    private float? Past(MadeUpPc.Sensor sensor, double age)
    {
        if ((IsSilent(sensor) && age < 12 * 60) || (sensor.Info.Id == _stopped && age < 120))
        {
            return null;
        }

#if NEW_LOOK
        if (age is > 170 * 3600 and < 171.05 * 3600)
        {
            return null; // off between the crash (Stability) and the next start
        }

        if (_trouble && MadeUpPc.EarlierAlerts.FirstOrDefault(a => a.Id == sensor.Info.Id) is { Id: not null } then
            && age / 3600 <= then.HoursAgo && age / 3600 >= then.HoursAgo - then.Hours)
        {
            return then.Value;
        }
#endif

        var now = age < 300 ? Now(sensor) ?? sensor.Value : sensor.Value;
        if (sensor.Wobble == 0)
        {
            return now;
        }

        var seed = sensor.Info.Id.Aggregate(17, (hash, c) => unchecked((hash * 31) + c)) & 0xFFFF;
        var level = age % 7200 > 2400 ? sensor.Low + ((now - sensor.Low) * 0.25) : now;
        var wave = Math.Sin((age / 37) + seed) + (0.5 * Math.Sin((age / 11) + (seed * 2)));
        return (float)Math.Clamp(level + (wave * sensor.Wobble * Math.Min(1, age / 20)), Math.Min(sensor.Low, now), Math.Max(sensor.Peak, now));
    }

    private static StabilityMessage Stability(DateTimeOffset now)
    {
        long Ago(double hours) => now.AddHours(-hours).ToUnixTimeMilliseconds();
        if (ReportPc.IsOn)
        {
            return new StabilityMessage(Ago(9), Ago(720), 0, 0, null, null, [], [], [], null, false); // a healthy PC
        }

        WheaEventInfo[] errors =
        [
            new(Ago(74), 19, false, "Processor Core", "Corrected Machine Check", "Internal parity error", "APIC ID 4", 3),
            new(Ago(75), 19, false, "Processor Core", "Corrected Machine Check", "Internal parity error", "APIC ID 4", 2),
            new(Ago(171), 18, true, "Processor Core", "Machine Check Exception", "Cache Hierarchy Error", "APIC ID 4", 1),
        ];

        // Counted from the errors themselves: just after midnight "3 days ago" and "74 hours ago" are different days.
        WheaDayCount[] days =
        [
            .. errors.GroupBy(e => DateTimeOffset.FromUnixTimeMilliseconds(e.TimeUnixMs).LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Select(day => new WheaDayCount(day.Key, day.Count(e => !e.IsFatal), day.Count(e => e.IsFatal))),
        ];
        return new StabilityMessage(Ago(9), Ago(720), 0, 3, Ago(74), Ago(171),
            days,
            errors,
            [
                new CrashReport("20261216-010203-1", Ago(171), Ago(171.05), "Blue screen: WHEA_UNCORRECTABLE_ERROR", 0x124, "WHEA_UNCORRECTABLE_ERROR", "The processor reported a hardware error it couldn't correct.",
                    [0, 0, 0, 0], ["Machine check", "", "", ""], false, true, @"C:\Windows\Minidump\121626-1.dmp", "The previous system shutdown was unexpected.", 1, 300,
                    [
                        new CrashSensorPeak(MadeUpPc.CpuPackage, "CPU Package", MadeUpPc.CpuName, SensorKind.Temperature, 91, 64, 96, 83, Ago(171.06)),
                        new CrashSensorPeak(MadeUpPc.Cpu + "/power/0", "CPU Package", MadeUpPc.CpuName, SensorKind.Power, 168, 71, 213, 140, Ago(171.06)),
                    ],
                    null, Ago(170)),
            ],
            null, false);
    }
}
