namespace EcoNext.Viewer;

public sealed class MainForm : Form
{
    private readonly TerrainMapControl _map;
    private readonly Terrain3DControl _view3d;
    private readonly NumericUpDown _seedBox;
    private readonly ToolStripStatusLabel _statusLabel;
    private readonly ToolStripButton _viewToggle;
    private readonly ToolStrip _detailBar;
    private readonly double _initialVoxelSize;
    private TerrainWorld? _boundWorld;
    private bool _threeDimensional;

    public MainForm(double voxelSizeMeters = 16)
    {
        _initialVoxelSize = voxelSizeMeters;
        Text = "EcoNext 地形查看器";
        ClientSize = new Size(1280, 820);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        _map = new TerrainMapControl { Dock = DockStyle.Fill };
        _view3d = new Terrain3DControl { Dock = DockStyle.Fill, Visible = false };
        _view3d.StatusChanged += text =>
        {
            if (_threeDimensional && _statusLabel is not null) _statusLabel.Text = text;
        };

        _seedBox = new NumericUpDown
        {
            Minimum = int.MinValue,
            Maximum = int.MaxValue,
            Value = new WorldSettings().Seed,
            Width = 120
        };
        var resolutionBox = new NumericUpDown
        {
            Minimum = 0.05m,
            Maximum = 16m,
            DecimalPlaces = 4,
            Increment = 0.25m,
            Value = (decimal)Math.Clamp(_initialVoxelSize, 0.05, 16),
            Width = 84
        };
        var generateButton = new ToolStripButton("生成");
        generateButton.Click += (_, _) =>
        {
            _map.LoadWorld((int)_seedBox.Value, (double)resolutionBox.Value);
            if (_threeDimensional)
            {
                _boundWorld = _map.World;
                _view3d.BindWorld(_map.World, _map.CenterSampleX, _map.CenterSampleY);
                _view3d.Focus();
            }
        };
        var resetButton = new ToolStripButton("重置视图");
        resetButton.Click += (_, _) =>
        {
            if (_threeDimensional) _view3d.ResetView();
            else _map.ResetView();
        };
        _viewToggle = new ToolStripButton("3D 视图") { CheckOnClick = true };
        _viewToggle.Click += (_, _) => SetThreeDimensional(_viewToggle.Checked);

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
        toolbar.Items.Add(new ToolStripControlHost(resolutionBox) { AutoSize = false, Width = 88 });
        toolbar.Items.Add(generateButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(resetButton);
        toolbar.Items.Add(_viewToggle);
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
        detailBar.Items.Add(sectionLabel);
        detailBar.Items.Add(new ToolStripControlHost(sectionSlider) { AutoSize = false, Width = 200 });
        detailBar.Items.Add(new ToolStripSeparator());
        detailBar.Items.Add(densityMinLabel);
        detailBar.Items.Add(new ToolStripControlHost(densityMinSlider) { AutoSize = false, Width = 180 });
        detailBar.Items.Add(densityMaxLabel);
        detailBar.Items.Add(new ToolStripControlHost(densityMaxSlider) { AutoSize = false, Width = 180 });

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
        Controls.Add(detailBar);
        Controls.Add(toolbar);
        Controls.Add(statusBar);

        Load += (_, _) =>
        {
            _map.LoadWorld((int)_seedBox.Value, (double)resolutionBox.Value);
            _map.Focus();
        };
    }

    private void SetThreeDimensional(bool enabled)
    {
        _threeDimensional = enabled;
        if (enabled)
        {
            if (!ReferenceEquals(_boundWorld, _map.World))
            {
                _boundWorld = _map.World;
                _view3d.BindWorld(_map.World, _map.CenterSampleX, _map.CenterSampleY);
            }

            _view3d.Visible = true;
            _view3d.BringToFront();
            _map.Visible = false;
            _detailBar.Visible = false;
            _view3d.Focus();
        }
        else
        {
            _view3d.Visible = false;
            _map.Visible = true;
            _detailBar.Visible = true;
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
