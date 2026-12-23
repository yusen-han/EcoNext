using EcoNext.Ecology;

namespace EcoNext.Viewer;

public sealed class MainForm : Form
{
    private readonly TerrainMapControl _map;
    private readonly Terrain3DControl _view3d;
    private readonly SectionProfileControl _sectionPanel;
    private readonly NumericUpDown _seedBox;
    private readonly NumericUpDown _resolutionBox;
    private readonly NumericUpDown _timeBox;
    private readonly ToolStripButton _speciesButton;
    private readonly ToolStripStatusLabel _statusLabel;
    private readonly ToolStripButton _viewToggle;
    private readonly ToolStripButton _wireframeToggle;
    private readonly ToolStripButton _boundaryToggle;
    private readonly ToolStripButton _sectionToggle;
    private readonly ToolStrip _detailBar;
    private readonly ToolStrip _threeDBar;
    private readonly IReadOnlyList<PlantSpecies> _speciesPool;
    private readonly double _initialVoxelSize;
    private ToolStripButton? _overviewToggle;
    private IReadOnlyList<PlantSpecies> _selectedSpecies;
    private TerrainWorld? _boundWorld;
    private bool _threeDimensional;

    public MainForm(double voxelSizeMeters = 16)
    {
        _initialVoxelSize = voxelSizeMeters;
        _speciesPool = ExampleSpeciesPool.Create();
        _selectedSpecies = _speciesPool;
        Text = "EcoNext 地形查看器";
        ClientSize = new Size(1280, 820);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        _map = new TerrainMapControl { Dock = DockStyle.Fill };
        _sectionPanel = new SectionProfileControl { Dock = DockStyle.Bottom, Height = 190, Visible = false };
        _view3d = new Terrain3DControl { Dock = DockStyle.Fill, Visible = false };
        _view3d.StatusChanged += text =>
        {
            if (_threeDimensional && _statusLabel is not null) _statusLabel.Text = text;
        };
        _map.ViewportChanged += () =>
        {
            if (_sectionPanel.Visible) _sectionPanel.Invalidate();
        };

        _seedBox = new NumericUpDown
        {
            Minimum = int.MinValue,
            Maximum = int.MaxValue,
            Value = new WorldSettings().Seed,
            Width = 120
        };
        _resolutionBox = new NumericUpDown
        {
            Minimum = 0.05m,
            Maximum = 16m,
            DecimalPlaces = 4,
            Increment = 0.25m,
            Value = (decimal)Math.Clamp(_initialVoxelSize, 0.05, 16),
            Width = 84
        };
        _timeBox = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 50_000_000,
            Increment = 10_000,
            ThousandsSeparator = true,
            Value = (decimal)new WorldSettings().GeologicalTimeYears,
            Width = 110
        };
        _speciesButton = new ToolStripButton();
        _speciesButton.Click += (_, _) =>
        {
            var chosen = SpeciesSelectionDialog.Show(this, _speciesPool, _selectedSpecies);
            if (chosen is null) return;
            _selectedSpecies = chosen;
            UpdateSpeciesButton();
            ReloadWorld();
        };
        UpdateSpeciesButton();

        var generateButton = new ToolStripButton("生成");
        generateButton.Click += (_, _) => ReloadWorld();
        var resetButton = new ToolStripButton("重置视图");
        resetButton.Click += (_, _) =>
        {
            if (_threeDimensional) _view3d.ResetView();
            else _map.ResetView();
        };
        _viewToggle = new ToolStripButton("3D 视图") { CheckOnClick = true };
        _viewToggle.Click += (_, _) => SetThreeDimensional(_viewToggle.Checked);
        _wireframeToggle = new ToolStripButton("线框") { CheckOnClick = true, Enabled = false, ToolTipText = "3D 视图线框模式（洞穴调试）" };
        _wireframeToggle.CheckedChanged += (_, _) => _view3d.Wireframe = _wireframeToggle.Checked;
        var exportButton = new ToolStripButton("导出 PNG");
        exportButton.Click += (_, _) => ExportPng();

        var layerBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Width = 140
        };
        foreach (var layer in MapLayers.All) layerBox.Items.Add(MapLayers.DisplayName(layer));
        layerBox.SelectedIndex = 0;
        var legendLabel = new ToolStripLabel(MapLayers.Legend(MapLayer.SurfaceMaterial))
        {
            ForeColor = SystemColors.GrayText
        };
        layerBox.SelectedIndexChanged += (_, _) =>
        {
            var layer = MapLayers.All[layerBox.SelectedIndex];
            _map.Layer = layer;
            legendLabel.Text = MapLayers.Legend(layer);
            _map.Focus();
        };

        var toolbar = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            Padding = new Padding(8, 3, 8, 3),
            RenderMode = ToolStripRenderMode.System
        };
        toolbar.Items.Add(new ToolStripLabel("种子"));
        toolbar.Items.Add(new ToolStripControlHost(_seedBox) { AutoSize = false, Width = 128 });
        toolbar.Items.Add(new ToolStripLabel("体素 m"));
        toolbar.Items.Add(new ToolStripControlHost(_resolutionBox) { AutoSize = false, Width = 88 });
        toolbar.Items.Add(new ToolStripLabel("地质时间 年"));
        toolbar.Items.Add(new ToolStripControlHost(_timeBox) { AutoSize = false, Width = 118 });
        toolbar.Items.Add(_speciesButton);
        toolbar.Items.Add(generateButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(resetButton);
        toolbar.Items.Add(_viewToggle);
        toolbar.Items.Add(_wireframeToggle);
        _overviewToggle = new ToolStripButton("概览")
        {
            CheckOnClick = true,
            ToolTipText = "手动切换到宏观概览（直接采样解析模型）；不勾选时始终显示精细瓦片"
        };
        _overviewToggle.CheckedChanged += (_, _) => _map.OverviewMode = _overviewToggle.Checked;
        toolbar.Items.Add(_overviewToggle);
        toolbar.Items.Add(exportButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripLabel("图层"));
        toolbar.Items.Add(new ToolStripControlHost(layerBox) { AutoSize = false, Width = 148 });
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(legendLabel);

        var detailBar = _detailBar = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            Padding = new Padding(8, 2, 8, 2),
            RenderMode = ToolStripRenderMode.System
        };
        _boundaryToggle = new ToolStripButton("区块边界") { CheckOnClick = true };
        _boundaryToggle.CheckedChanged += (_, _) => _map.ShowChunkBoundaries = _boundaryToggle.Checked;
        _sectionToggle = new ToolStripButton("剖面视图") { CheckOnClick = true };
        _sectionToggle.CheckedChanged += (_, _) => UpdateSectionVisibility();
        var sectionLabel = new ToolStripLabel("截面 4096 m");
        var sectionSlider = CreateSlider(-2048, 4096, 4096);
        sectionSlider.ValueChanged += (_, _) =>
        {
            _map.SectionHeightMeters = sectionSlider.Value;
            sectionLabel.Text = $"截面 {sectionSlider.Value} m";
        };
        var densityMinLabel = new ToolStripLabel("区间下限 -200 m");
        var densityMinSlider = CreateSlider(-2048, 4096, -200);
        densityMinSlider.ValueChanged += (_, _) =>
        {
            _map.DensityMinZ = densityMinSlider.Value;
            densityMinLabel.Text = $"区间下限 {densityMinSlider.Value} m";
        };
        var densityMaxLabel = new ToolStripLabel("上限 100 m");
        var densityMaxSlider = CreateSlider(-2048, 4096, 100);
        densityMaxSlider.ValueChanged += (_, _) =>
        {
            _map.DensityMaxZ = densityMaxSlider.Value;
            densityMaxLabel.Text = $"上限 {densityMaxSlider.Value} m";
        };
        detailBar.Items.Add(_boundaryToggle);
        detailBar.Items.Add(_sectionToggle);
        detailBar.Items.Add(new ToolStripSeparator());
        detailBar.Items.Add(sectionLabel);
        detailBar.Items.Add(new ToolStripControlHost(sectionSlider) { AutoSize = false, Width = 180 });
        detailBar.Items.Add(new ToolStripSeparator());
        detailBar.Items.Add(densityMinLabel);
        detailBar.Items.Add(new ToolStripControlHost(densityMinSlider) { AutoSize = false, Width = 150 });
        detailBar.Items.Add(densityMaxLabel);
        detailBar.Items.Add(new ToolStripControlHost(densityMaxSlider) { AutoSize = false, Width = 150 });

        var threeDBar = _threeDBar = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            Padding = new Padding(8, 2, 8, 2),
            RenderMode = ToolStripRenderMode.System,
            Visible = false
        };
        var rangeValueLabel = new ToolStripLabel("自动（按体素精度）");
        var rangeSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = Terrain3DControl.MaxMeshRadiusChunks,
            Value = 0,
            TickFrequency = 4,
            SmallChange = 1,
            LargeChange = 4,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Height = 24
        };
        var rangeHost = new ToolStripControlHost(rangeSlider)
        {
            AutoSize = false,
            Width = 220,
            ToolTipText = "3D 网格半径（区块，1 区块 = 64 m）；0 为自动。固定大范围在细体素精度下重建较慢。"
        };
        rangeSlider.ValueChanged += (_, _) =>
        {
            var radius = rangeSlider.Value;
            _view3d.MeshRadiusChunks = radius;
            rangeValueLabel.Text = radius <= 0
                ? "自动（按体素精度）"
                : $"{radius} 区块半径 · 跨度 {(2 * radius + 1) * WorldDefinition.ChunkPhysicalSizeMeters / 1000.0:0.00} km";
        };
        threeDBar.Items.Add(new ToolStripLabel("3D 范围"));
        threeDBar.Items.Add(rangeHost);
        threeDBar.Items.Add(rangeValueLabel);

        _statusLabel = new ToolStripStatusLabel
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoSize = false
        };
        var statusBar = new StatusStrip { SizingGrip = false };
        statusBar.Items.Add(_statusLabel);

        _map.StatusChanged += text =>
        {
            if (!_threeDimensional && _statusLabel is not null) _statusLabel.Text = text;
        };

        Controls.Add(_view3d);
        Controls.Add(_map);
        Controls.Add(_sectionPanel);
        Controls.Add(detailBar);
        Controls.Add(_threeDBar);
        Controls.Add(toolbar);
        Controls.Add(statusBar);

        Load += (_, _) =>
        {
            _sectionPanel.Bind(_map);
            ReloadWorld();
            _map.Focus();
        };
    }

    private void UpdateSpeciesButton()
    {
        _speciesButton.Text = $"物种 {_selectedSpecies.Count}/{_speciesPool.Count}";
        _speciesButton.ToolTipText = string.Join("、", _selectedSpecies.Select(species => species.Name));
    }

    private void ReloadWorld()
    {
        var seed = (int)_seedBox.Value;
        var voxelSize = (double)_resolutionBox.Value;
        var time = (double)_timeBox.Value;
        _map.LoadWorld(seed, voxelSize, time, _selectedSpecies);
        _sectionPanel.Invalidate();
        if (_threeDimensional)
        {
            _boundWorld = _map.World;
            _view3d.BindWorld(_map.World, _map.CenterWorldX, _map.CenterWorldY);
            _view3d.Focus();
        }
    }

    private void UpdateSectionVisibility()
    {
        _sectionPanel.Visible = !_threeDimensional && _sectionToggle.Checked;
        if (_sectionPanel.Visible) _sectionPanel.BringToFront();
        _map.Focus();
    }

    private void ExportPng()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "导出 PNG",
            Filter = "PNG 图像 (*.png)|*.png",
            DefaultExt = "png",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"econext-seed{(int)_seedBox.Value}-{( _threeDimensional ? "3d" : MapLayers.DisplayName(_map.Layer))}.png"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var bitmap = _threeDimensional ? _view3d.RenderToBitmap() : _map.RenderToBitmap();
            bitmap.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png);
            _statusLabel.Text = $"已导出 {dialog.FileName}（{bitmap.Width}x{bitmap.Height}）";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"导出失败：{exception.Message}", "导出 PNG", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetThreeDimensional(bool enabled)
    {
        _threeDimensional = enabled;
        _wireframeToggle.Enabled = enabled;
        if (enabled)
        {
            if (!ReferenceEquals(_boundWorld, _map.World))
            {
                _boundWorld = _map.World;
                _view3d.BindWorld(_map.World, _map.CenterWorldX, _map.CenterWorldY);
            }

            _view3d.Visible = true;
            _view3d.BringToFront();
            _map.Visible = false;
            _detailBar.Visible = false;
            _threeDBar.Visible = true;
            _sectionPanel.Visible = false;
            _view3d.Focus();
        }
        else
        {
            _view3d.Visible = false;
            _threeDBar.Visible = false;
            _map.Visible = true;
            _detailBar.Visible = true;
            UpdateSectionVisibility();
            _map.Focus();
            _map.Refresh();
        }
    }

    private static TrackBar CreateSlider(int minimum, int maximum, int value) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Value = Math.Clamp(value, minimum, maximum),
        TickFrequency = 1024,
        SmallChange = 32,
        LargeChange = 512,
        TickStyle = TickStyle.None,
        AutoSize = false,
        Height = 24
    };
}
