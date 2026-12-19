using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.App;

public abstract class Bindable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>One line in the list; updated in place from each poll.</summary>
public sealed class DownloadRow : Bindable
{
    private DownloadRecord _record = null!;
    private string _size = "", _speed = "", _eta = "", _status = "", _state = "";
    private double _progress;
    private string? _bitfield;
    private int _numPieces, _connections;

    public long Id { get; }
    public DownloadRow(DownloadSnapshot s) { Id = s.Record.Id; Update(s); }

    public DownloadRecord Record { get => _record; private set => Set(ref _record, value); }
    public string Size { get => _size; private set => Set(ref _size, value); }
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public string Speed { get => _speed; private set => Set(ref _speed, value); }
    public string Eta { get => _eta; private set => Set(ref _eta, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    /// <summary>Running, Paused, Finished or Failed: what the strand bar draws.</summary>
    public string State { get => _state; private set => Set(ref _state, value); }
    public string? Bitfield { get => _bitfield; private set => Set(ref _bitfield, value); }
    public int NumPieces { get => _numPieces; private set => Set(ref _numPieces, value); }
    public int Connections { get => _connections; private set => Set(ref _connections, value); }

    public void Update(DownloadSnapshot s)
    {
        var r = s.Record;
        Record = r;
        Size = r.TotalBytes is { } t ? Units.Size(t) : r.DoneBytes > 0 ? Units.Size(r.DoneBytes) : "";
        Progress = r.Status == DownloadStatus.Finished ? 1 : r.TotalBytes is > 0 ? Math.Clamp((double)r.DoneBytes / r.TotalBytes.Value, 0, 1) : 0;
        Speed = s.SpeedBps > 0 ? Units.Speed(s.SpeedBps) : "";
        Eta = r.Status == DownloadStatus.Seeding ? Units.Transfer(r.DoneBytes, r.UploadedBytes)
            : s.SpeedBps > 0 && r.TotalBytes is { } total ? Units.Eta(total - r.DoneBytes, s.SpeedBps) : "";
        Connections = s.Connections;
        if (s.Bitfield != null) { Bitfield = s.Bitfield; NumPieces = s.NumPieces; }
        State = r.Status switch
        {
            DownloadStatus.Finished or DownloadStatus.Seeding => "Finished",
            DownloadStatus.Failed or DownloadStatus.Expired => "Failed",
            DownloadStatus.Downloading or DownloadStatus.Joining or DownloadStatus.GettingInfo => "Running",
            _ => "Paused",
        };
        Status = r.Status switch
        {
            DownloadStatus.Queued => "Waiting",
            DownloadStatus.Downloading => "Downloading",
            DownloadStatus.Joining => "Joining into .mp4",
            DownloadStatus.GettingInfo => "Getting info",
            DownloadStatus.PickingFiles => "Pick files",
            DownloadStatus.Seeding => "Seeding",
            DownloadStatus.Paused => "Paused",
            DownloadStatus.Finished => "Done",
            DownloadStatus.Expired => r.Error ?? "Link expired",
            DownloadStatus.Failed => "Failed: " + (r.Error ?? "unknown error"),
            _ => r.Status.ToString(),
        };
    }
}

public sealed class MainViewModel : Bindable
{
    private string _selectedView = "All";
    private string _totalSpeed = Units.Speed(0);
    private DownloadRow? _selected;
    private bool _isEmpty = true;
    private double _taskbarProgress;
    private bool _anyActive;
    private bool _privateUnlocked;

    public ObservableCollection<DownloadRow> Rows { get; } = [];
    public ICollectionView View { get; }

    public MainViewModel()
    {
        View = CollectionViewSource.GetDefaultView(Rows);
        View.Filter = o => o is DownloadRow r && IsVisible(r);
        View.SortDescriptions.Add(new SortDescription(nameof(DownloadRow.Id), ListSortDirection.Descending));
    }

    public string SelectedView
    {
        get => _selectedView;
        set { Set(ref _selectedView, value); Refilter(); }
    }

    /// <summary>Private rows show (in "Private") only while this is true; the private lock drives it.</summary>
    public bool PrivateUnlocked
    {
        get => _privateUnlocked;
        set { Set(ref _privateUnlocked, value); Refilter(); }
    }

    public bool IsVisible(DownloadRow r) => Views.Visible(r.Record, SelectedView, PrivateUnlocked);

    // A selection the view no longer shows is dropped, so the details pane never shows a hidden row.
    private void Refilter()
    {
        View.Refresh();
        IsEmpty = View.IsEmpty;
        if (Selected != null && !IsVisible(Selected)) Selected = null;
    }

    public DownloadRow? Selected { get => _selected; set => Set(ref _selected, value); }
    public string TotalSpeed { get => _totalSpeed; private set => Set(ref _totalSpeed, value); }
    public bool IsEmpty { get => _isEmpty; private set => Set(ref _isEmpty, value); }
    public double TaskbarProgress { get => _taskbarProgress; private set => Set(ref _taskbarProgress, value); }
    public bool AnyActive { get => _anyActive; private set => Set(ref _anyActive, value); }

    public void Update(IReadOnlyList<DownloadSnapshot> list, long totalSpeed)
    {
        var byId = Rows.ToDictionary(r => r.Id);
        var changedView = false;
        foreach (var s in list)
        {
            if (byId.Remove(s.Record.Id, out var row))
            {
                var (before, wasPrivate) = (row.Record.Status, row.Record.IsPrivate);
                row.Update(s);
                changedView |= before != s.Record.Status || wasPrivate != s.Record.IsPrivate;
            }
            else
            {
                Rows.Add(new DownloadRow(s));
            }
        }
        foreach (var gone in byId.Values) Rows.Remove(gone);
        if (changedView) Refilter();
        else IsEmpty = View.IsEmpty;

        TotalSpeed = Units.Speed(totalSpeed);
        var active = list.Where(s => s.Record.Status == DownloadStatus.Downloading && s.Record.TotalBytes > 0).ToList();
        AnyActive = active.Count > 0;
        var sumTotal = active.Sum(s => s.Record.TotalBytes!.Value);
        TaskbarProgress = sumTotal > 0 ? (double)active.Sum(s => s.Record.DoneBytes) / sumTotal : 0;
    }
}
