using Cuetra.Core.Overlays;
using Cuetra.Core.Timers;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>A goal, timer, stat or anything else a data widget can show.</summary>
public sealed record DataChoice(string Id, string Title)
{
    // Lists that ignore DisplayMemberPath show the name too.
    public override string ToString() => Title;
}

/// <summary>
/// The data widget editor on Overlays > Canvas: what a Goal, Timer, Viewers, Counter, Variable or Top list
/// widget shows, its look and its motion, beside a live preview of its own browser source.
/// </summary>
public sealed partial class CanvasesPage
{
    bool _dataOpen;

    /// <summary>A data widget is open in its editor.</summary>
    public bool IsDataOpen => _dataOpen;
    public bool DataIsGoal => DataType == WidgetTypes.Goal;
    public bool DataIsTimer => DataType == WidgetTypes.Timer;
    public bool DataIsList => DataType == WidgetTypes.TopList;
    /// <summary>Counter and Variable name a variable instead of picking from a list.</summary>
    public bool DataNamesVariable => DataType is WidgetTypes.Counter or WidgetTypes.Variable;
    public bool DataPicksSource => !DataNamesVariable;
    public bool DataHasMax => DataNamesVariable;
    public bool DataIsCounter => DataType == WidgetTypes.Counter;
    public bool DataHasDone => DataType is WidgetTypes.Goal or WidgetTypes.Timer || DataNamesVariable;

    string DataType => _dataOpen ? _settings?.Type ?? "" : "";
    WidgetData Data => _settings?.Data ?? new WidgetData();

    /// <summary>The preview: the widget's own browser source, with the Try buttons and notes.</summary>
    public string DataPreviewUrl => _dataOpen && _settings is { } w ? UrlOf(_widgetStore, w.Id) + "?preview=1" : "about:blank";
    public string DataSize => _settings is { } w ? $"{w.Width} x {w.Height}" : "";
    public double DataWidth => _settings?.Width ?? 400;
    public double DataHeight => _settings?.Height ?? 200;
    /// <summary>The widget store's folder, for the preview's browser profile.</summary>
    public string WidgetFolder => _widgetStore.Folder;

    public string DataSourceTitle => DataType switch
    {
        WidgetTypes.Goal => "Goal",
        WidgetTypes.Timer => "Timer",
        WidgetTypes.Viewers => "Shows",
        WidgetTypes.TopList => "Ranked by",
        WidgetTypes.Counter => "Counter",
        _ => "Variable",
    };

    /// <summary>What the Shows list offers for this type.</summary>
    public IReadOnlyList<DataChoice> DataSources => DataType switch
    {
        WidgetTypes.Goal => _s.Host.Goals.All().Select(g => new DataChoice(g.Id, g.Name)).ToList(),
        WidgetTypes.Timer => _s.Host.Timers.All().Where(t => t.Mode != TimerMode.Schedule).Select(t => new DataChoice(t.Id, t.Name)).ToList(),
        WidgetTypes.Viewers => DataWidgets.LiveStats.Select(s => new DataChoice(s.Key, s.Title)).ToList(),
        WidgetTypes.TopList => ViewerBoard.Stats(_s.Host.Points.Currencies).Where(s => !s.IsDate).Select(s => new DataChoice(s.Key, s.Title)).ToList(),
        _ => [],
    };

    /// <summary>Global variables, for the Counter and Variable name box.</summary>
    public IReadOnlyList<string> DataVariables => _s.Host.Variables.Globals.Select(g => g.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    public string? DataSource
    {
        get => Data.Source ?? (DataPicksSource ? DataSources.FirstOrDefault()?.Id : null);
        set
        {
            var v = (value ?? "").Trim().Trim('%');
            if (DataNamesVariable && v.Length > 0 && !Cuetra.Core.Variables.VariableStore.IsValidName(v))
            {
                Message = "Use letters, numbers, dots, dashes and underscores for the name, like deaths.";
                Raise();
                return;
            }
            SaveData(d => d.Source = v.Length == 0 ? null : v);
            if (DataIsCounter && v.Length > 0) MakeCounter(v);
            Message = null;
        }
    }

    public string DataText { get => Data.Text ?? ""; set => SaveData(d => d.Text = Blank(value)); }
    public string DataDoneText { get => Data.DoneText ?? ""; set => SaveData(d => d.DoneText = Blank(value)); }
    public string DataMax { get => Data.Max ?? ""; set => SaveData(d => d.Max = Blank(value)); }
    public int DataCount { get => Data.Count; set => SaveData(d => d.Count = Math.Clamp(value, 1, 10)); }
    public IReadOnlyList<int> DataCounts { get; } = [3, 5, 10];

    /// <summary>What the words can say, like %current% and %target%.</summary>
    public string DataWords => DataType switch
    {
        WidgetTypes.Goal => "Use %current%, %target%, %left%, %percent% and %name%, or any variable.",
        WidgetTypes.Timer => "Use %time% and %name%, or any variable.",
        WidgetTypes.TopList => "Each line: %rank%, %user% and %value%.",
        WidgetTypes.Viewers => "Use %current% and %name%, or any variable.",
        _ => "Use %current% for the value, %percent% with a most, or any variable.",
    };

    public string DataTextHint => DataType switch
    {
        WidgetTypes.Goal => "%current% / %target%",
        WidgetTypes.Timer => "%time%",
        WidgetTypes.TopList => "%rank%. %user%  %value%",
        _ => "%current%",
    };

    // ------------------------------------------------------------------ look and motion

    static readonly Dictionary<string, string> LookNames = new()
    {
        [WidgetData.Bar] = "Bar", [WidgetData.Ring] = "Ring", [WidgetData.Number] = "Number", [WidgetData.Pill] = "Pill",
        [WidgetData.Blocks] = "Blocks", [WidgetData.Ticker] = "Ticker", [WidgetData.List] = "List",
    };

    IReadOnlyList<string> LookIds => DataType == WidgetTypes.TopList ? WidgetData.ListLooks : WidgetData.Looks;
    public IReadOnlyList<string> DataLookTitles => LookIds.Select(l => LookNames[l]).ToList();

    public int DataLookIndex
    {
        get => LookIds.ToList().IndexOf(WidgetData.LookFor(DataType, Data.Look));
        set { if (value >= 0 && value < LookIds.Count) SaveData(d => d.Look = LookIds[value]); }
    }

    static readonly string[] ChangeIds = [WidgetData.CountUp, WidgetData.Pop, WidgetData.NoMotion];
    static readonly string[] DoneIds = [WidgetData.Shine, WidgetData.Confetti, WidgetData.NoMotion];
    public IReadOnlyList<string> DataChangeTitles { get; } = ["Count up", "Pop", "None"];
    public IReadOnlyList<string> DataDoneTitles { get; } = ["Shine", "Confetti", "None"];
    public int DataChangeIndex { get => Math.Max(0, Array.IndexOf(ChangeIds, Data.Change)); set { if (value >= 0) SaveData(d => d.Change = ChangeIds[value]); } }
    public int DataDoneIndex { get => Math.Max(0, Array.IndexOf(DoneIds, Data.Done)); set { if (value >= 0) SaveData(d => d.Done = DoneIds[value]); } }

    public double DataTextSize { get => Data.Size; set => SaveData(d => d.Size = Math.Clamp(Math.Round(value), 8, 400)); }
    public bool DataSquare { get => Data.Square; set => SaveData(d => d.Square = value); }

    /// <summary>Colors come from the overlay theme until you pick your own.</summary>
    public bool DataOwnColors
    {
        get => Data.Fill is not null || Data.TextColor is not null;
        set
        {
            if (value == DataOwnColors) return;
            SaveData(d => (d.Fill, d.TextColor) = value ? ("#FF6B3D", "#FFFFFF") : (null, null));
            DataFill.Refresh();
            DataTextColor.Refresh();
        }
    }

    public CanvasColor DataFill { get; private set; } = null!;
    public CanvasColor DataTextColor { get; private set; } = null!;

    void MakeDataColors()
    {
        DataFill = new CanvasColor("Fill", () => _settings?.Data?.Fill, c => SaveData(d => d.Fill = c));
        DataTextColor = new CanvasColor("Text", () => _settings?.Data?.TextColor, c => SaveData(d => d.TextColor = c));
    }

    // ------------------------------------------------------------------ Try

    public string DataTryNote => DataIsCounter
        ? "These change the real counter, like a recipe would."
        : "Moves the preview only. Your real data is left alone.";

    public RelayCommand DataMinus => new(() => DataTry(-1));
    public RelayCommand DataPlus => new(() => DataTry(1));
    public RelayCommand DataFillUp => new(() =>
    {
        if (_settings is not { } w) return;
        if (DataIsCounter) { if (DataWidgetsNow.Read(w).Max is { } max) SetCounter(max); else Message = "Give the counter a most first."; return; }
        DataWidgetsNow.TryFill(w);
    });
    public RelayCommand DataReset => new(() =>
    {
        if (_settings is not { } w) return;
        if (DataIsCounter) SetCounter(0); else DataWidgetsNow.TryReset(w.Id);
    });

    DataWidgets DataWidgetsNow => _s.Host.DataWidgets;

    void DataTry(decimal amount)
    {
        if (_settings is not { } w) return;
        if (!DataIsCounter) { DataWidgetsNow.TryAdd(w.Id, DataType == WidgetTypes.Timer ? amount * 60 : amount); return; }
        if (CounterName is not { } name) { Message = "Name the counter first, like deaths."; return; }
        _s.Host.Variables.AddGlobal(name, amount, remembered: true);
    }

    string? CounterName => string.IsNullOrWhiteSpace(_settings?.Data?.Source) ? null : _settings!.Data!.Source!.Trim();

    void SetCounter(decimal value)
    {
        if (CounterName is not { } name) { Message = "Name the counter first, like deaths."; return; }
        _s.Host.Variables.SetGlobal(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture), remembered: true);
    }

    /// <summary>A counter is a global number variable: made at 0 and remembered, unless it is already there.</summary>
    void MakeCounter(string name)
    {
        if (_s.Host.Variables.GetGlobal(name) is null) _s.Host.Variables.SetGlobal(name, "0", remembered: true);
        Raise(nameof(DataVariables));
    }

    /// <summary>The next free counter name: counter, counter2, counter3.</summary>
    string NextCounterName()
    {
        var used = _widgetStore.All.Where(w => w.Type == WidgetTypes.Counter).Select(w => w.Data?.Source ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? "counter" : "counter" + n;
            if (!used.Contains(name) && _s.Host.Variables.GetGlobal(name) is null) return name;
        }
    }

    // ------------------------------------------------------------------ open, save, close

    void OpenData(CanvasFile w, string? from)
    {
        if (_tuberOpen) CloseTuber();
        if (_canvas is not null) { StopPlaying(); _ticker?.Dispose(); _ticker = null; _canvas = null; _store = _canvasStore; }
        _returnTo = from;
        PickingType = false;
        PickingWidget = false;
        EditSettings(w);
        _dataOpen = true;
        Message = null;
        RaiseData();
        RaiseAll();
    }

    void CloseData()
    {
        if (_settings is { } w) DataWidgetsNow.TryReset(w.Id);
        _dataOpen = false;
        EditSettings(null);
        RaiseData();
        if (_returnTo is { } back && _canvasStore.Find(back) is not null) { _returnTo = null; Open(back); return; }
        _returnTo = null;
        ShowWidgets = true;
        RefreshList();
        RaiseAll();
    }

    void SaveData(Action<WidgetData> change)
    {
        if (_settings is null) return;
        SaveSettings(w => { w.Data ??= new WidgetData(); change(w.Data); });
        RaiseData();
    }

    void RaiseData()
    {
        foreach (var n in new[] { nameof(IsDataOpen), nameof(HasSettings), nameof(DataIsGoal), nameof(DataIsTimer), nameof(DataIsList), nameof(DataNamesVariable), nameof(DataPicksSource),
            nameof(DataHasMax), nameof(DataIsCounter), nameof(DataHasDone), nameof(DataPreviewUrl), nameof(DataSize), nameof(DataWidth), nameof(DataHeight), nameof(DataSourceTitle),
            nameof(DataSources), nameof(DataVariables), nameof(DataSource), nameof(DataText), nameof(DataDoneText), nameof(DataMax), nameof(DataCount), nameof(DataWords), nameof(DataTextHint),
            nameof(DataLookTitles), nameof(DataLookIndex), nameof(DataChangeIndex), nameof(DataDoneIndex), nameof(DataTextSize), nameof(DataSquare), nameof(DataOwnColors), nameof(DataTryNote),
            nameof(EditorGlyph), nameof(EditorColor), nameof(WidgetReach), nameof(EditorNote), nameof(SettingsName), nameof(IsList) })
            Raise(n);
        DataFill?.Refresh();
        DataTextColor?.Refresh();
    }

    public RelayCommand DataCopyLink => new(() => { if (_settings is { } w) CopyWidgetLink(w); });
    public RelayCommand DataAddToObs => new(() => { if (_settings is { } w) AddToObsFor(_widgetStore, w); });

    internal void AddToObsFor(CanvasStore store, CanvasFile w) =>
        AddToObsPage.Opener(_s, _ui, () => (w.Name, UrlOf(store, w.Id), w.Width, w.Height)).Execute(null);

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
