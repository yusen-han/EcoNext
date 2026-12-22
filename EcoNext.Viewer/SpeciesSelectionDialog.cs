using EcoNext.Ecology;

namespace EcoNext.Viewer;

/// <summary>物种列表选择对话框：为当前世界勾选参与生态位模拟的植物物种。</summary>
internal sealed class SpeciesSelectionDialog : Form
{
    private readonly CheckedListBox _list;
    private readonly IReadOnlyList<PlantSpecies> _pool;

    private SpeciesSelectionDialog(IReadOnlyList<PlantSpecies> pool, IReadOnlyList<PlantSpecies> selected)
    {
        _pool = pool;
        Text = "选择物种";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(360, 420);

        _list = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            IntegralHeight = false
        };
        var selectedIds = new HashSet<string>(selected.Select(species => species.Id), StringComparer.Ordinal);
        foreach (var species in pool)
        {
            var item = new SpeciesItem(species);
            _list.Items.Add(item, selectedIds.Contains(species.Id));
        }

        var selectAll = new Button { Text = "全选", AutoSize = true };
        selectAll.Click += (_, _) => SetAll(true);
        var clearAll = new Button { Text = "全不选", AutoSize = true };
        clearAll.Click += (_, _) => SetAll(false);
        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        AcceptButton = ok;
        CancelButton = cancel;

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(6)
        };
        actions.Controls.Add(ok);
        actions.Controls.Add(cancel);
        actions.Controls.Add(clearAll);
        actions.Controls.Add(selectAll);

        Controls.Add(_list);
        Controls.Add(actions);
    }

    private void SetAll(bool value)
    {
        for (var i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, value);
    }

    public static IReadOnlyList<PlantSpecies>? Show(IWin32Window owner, IReadOnlyList<PlantSpecies> pool,
        IReadOnlyList<PlantSpecies> selected)
    {
        using var dialog = new SpeciesSelectionDialog(pool, selected);
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        var result = new List<PlantSpecies>();
        for (var i = 0; i < dialog._list.Items.Count; i++)
        {
            if (dialog._list.GetItemChecked(i) && dialog._list.Items[i] is SpeciesItem item)
                result.Add(item.Species);
        }

        return result;
    }

    private sealed class SpeciesItem(PlantSpecies species)
    {
        public PlantSpecies Species { get; } = species;
        public override string ToString() =>
            $"{Species.Name}  ({Species.Id} · {Species.FunctionalType})";
    }
}
