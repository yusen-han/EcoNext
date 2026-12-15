namespace EcoNext.Viewer;

public sealed class MainForm : Form
{
    private readonly TerrainMapControl _map;
    private readonly NumericUpDown _seedBox;
    private readonly ToolStripStatusLabel _statusLabel;

    public MainForm()
    {
        Text = "EcoNext 地形查看器";
        ClientSize = new Size(1280, 820);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        _map = new TerrainMapControl { Dock = DockStyle.Fill };

        _seedBox = new NumericUpDown
        {
            Minimum = int.MinValue,
            Maximum = int.MaxValue,
            Value = new WorldSettings().Seed,
            Width = 120
        };
        var generateButton = new ToolStripButton("生成");
        generateButton.Click += (_, _) => _map.LoadWorld((int)_seedBox.Value);
        var resetButton = new ToolStripButton("重置视图");
        resetButton.Click += (_, _) => _map.ResetView();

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
        toolbar.Items.Add(generateButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(resetButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripLabel("图层"));
        toolbar.Items.Add(new ToolStripControlHost(layerBox) { AutoSize = false, Width = 148 });
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(legendLabel);

        _statusLabel = new ToolStripStatusLabel
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoSize = false
        };
        var statusBar = new StatusStrip { SizingGrip = false };
        statusBar.Items.Add(_statusLabel);

        _map.StatusChanged += text => _statusLabel.Text = text;

        Controls.Add(_map);
        Controls.Add(toolbar);
        Controls.Add(statusBar);

        Load += (_, _) =>
        {
            _map.LoadWorld((int)_seedBox.Value);
            _map.Focus();
        };
    }
}
