using Com.WinCleaner.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.WinCleaner.Models;

/// <summary>掃描結果依「分類＋風險」彙總的一列。</summary>
public sealed class ScanGroup : ObservableObject
{
    private readonly List<ScanItem> _items = [];
    private int _selectedCount;
    private Action<ScanGroup, bool>? _selectionRequested;

    private ScanGroup(ScanItem first)
    {
        Name = first.GroupName;
        RiskLevel = first.RiskLevel;
        Reason = first.Reason;
        RiskLabel = first.RiskLabel;
    }

    public string Name { get; }
    public RiskLevel RiskLevel { get; }
    public string RiskLabel { get; }
    public string Reason { get; }
    public IReadOnlyList<ScanItem> Items => _items;
    public long SizeBytes { get; private set; }
    public string FormattedSize => ByteSizeFormatter.Format(SizeBytes);
    public int SelectedCount => _selectedCount;
    public string CountText => $"已勾選 {_selectedCount:N0} / {_items.Count:N0}";

    /// <summary>true＝全選、false＝全不選、null＝部分勾選。</summary>
    public bool? SelectionState
    {
        get => _selectedCount == 0 ? false : _selectedCount == _items.Count ? true : null;
        // 由雙向繫結寫入（滑鼠、鍵盤與 UI Automation 皆會經過這裡）
        set
        {
            if (value is bool select)
            {
                _selectionRequested?.Invoke(this, select);
            }
        }
    }

    public static IReadOnlyList<ScanGroup> Build(
        IEnumerable<ScanItem> items,
        Action<ScanGroup, bool>? selectionRequested = null)
    {
        var groups = new Dictionary<(string, RiskLevel), ScanGroup>();
        foreach (var item in items)
        {
            var key = (item.GroupName, item.RiskLevel);
            if (!groups.TryGetValue(key, out var group))
            {
                groups[key] = group = new ScanGroup(item) { _selectionRequested = selectionRequested };
            }

            group._items.Add(item);
            group.SizeBytes += item.SizeBytes;
            if (item.IsSelected)
            {
                group._selectedCount++;
            }
        }

        return groups.Values.OrderByDescending(g => g.SizeBytes).ToList();
    }

    public void RefreshSelection()
    {
        _selectedCount = _items.Count(i => i.IsSelected);
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(SelectionState));
    }

    public override string ToString() => Name;
}
