using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Media.Ocr;

internal sealed class RegionPicker : Form
{
    Rectangle fit, box;
    Point start;
    bool drag;
    Bitmap frame;
    public Rectangle Selection;
    public RegionPicker(Bitmap image, string field)
    {
        frame = image;
        Text = "Drag around " + field + " text | Esc cancels";
        ClientSize = new Size(940, 600);
        DoubleBuffered = true;
        KeyPreview = true;
        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape)
                Close();
        };
        MouseDown += (s, e) =>
        {
            if (e.Button == MouseButtons.Left && fit.Contains(e.Location))
            {
                start = e.Location;
                drag = true;
            }
        };
        MouseMove += (s, e) =>
        {
            if (drag)
            {
                box = Rectangle.Intersect(fit, Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y),
                                                                  Math.Max(start.X, e.X), Math.Max(start.Y, e.Y)));
                Invalidate();
            }
        };
        MouseUp += (s, e) =>
        {
            if (!drag)
                return;
            drag = false;
            if (box.Width < 3 || box.Height < 3)
                return;
            Selection = Rectangle.FromLTRB(
                (box.Left - fit.Left) * frame.Width / fit.Width, (box.Top - fit.Top) * frame.Height / fit.Height,
                (box.Right - fit.Left) * frame.Width / fit.Width, (box.Bottom - fit.Top) * frame.Height / fit.Height);
            if (Selection.Width > 0 && Selection.Height > 0)
                DialogResult = DialogResult.OK;
        };
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        double z = Math.Min((double)ClientSize.Width / frame.Width, (double)ClientSize.Height / frame.Height);
        int w = (int)(frame.Width * z), h = (int)(frame.Height * z);
        if (w < 1 || h < 1)
            return;
        fit = new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
        e.Graphics.DrawImage(frame, fit);
        if (drag)
            e.Graphics.DrawRectangle(Pens.Lime, box);
    }
}
internal class Profile
{
    public int width, height;
    public Dictionary<string, int[]> regions = new Dictionary<string, int[]>();
    public List<string> monsterNames = new List<string>();
    public string deathTemplateFolder = "";
}
internal sealed class Ledger : Form
{
    ComboBox windows = new ComboBox(), fields = new ComboBox();
    Label status = new Label(), totals = new Label();
    ListView visits = new ListView(), quests = new ListView(), readings = new ListView(), history = new ListView(),
             shops = new ListView(), monsters = new ListView(), events = new ListView();
    FlowLayoutPanel actions = new FlowLayoutPanel();
    Timer timer = new Timer();
    Dictionary<string, Metric> metrics = new Dictionary<string, Metric>();
    TextBox itemSearch = new TextBox(), priceLimit = new TextBox();
    TextBox monsterNames = new TextBox();
    Label priceSummary = new Label(), deathFolderSummary = new Label();
    Profile profile = new Profile();
    GameWindow target;
    bool running, busy, visionBusy;
    int generation;
    OcrEngine engine;
    string file, map = "", stage = "", level = "", pendingMap = "", pendingLevel = "";
    double seconds;
    long previousTick;
    Stopwatch watch = Stopwatch.StartNew();
    long killCount, itemDropCount;
    int nextTrackId;
    readonly Dictionary<int, MonsterTrack> targetTracks = new Dictionary<int, MonsterTrack>();
    Dictionary<string, int> previousLootLines = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ResourceMetric> resources = new Dictionary<string, ResourceMetric>();
    DeathAnimationLibrary deathLibrary;
    readonly string settings = Path.Combine(Data.Root, "regions.json"),
                    shopFile = Path.Combine(Data.Root, "shops.jsonl");
    Button start, stop, select, refresh, remove, scan, inspect, findGame;
    Button monsterSelect, monsterSave, deathFolderButton, lootFeedButton;
    Timer visionTimer = new Timer();
    public Ledger()
    {
        Directory.CreateDirectory(Data.Root);
        Text = "Maple Session Ledger";
        MinimumSize = new Size(830, 510);
        Size = new Size(990, 620);
        Font = new Font("Segoe UI", 10);
        var layout =
            new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12) };
        for (int i = 0; i < 4; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        var source = Row();
        layout.Controls.Add(source);
        source.Controls.Add(new Label { Text = "Game window", AutoSize = true, Margin = new Padding(3, 9, 4, 3) });
        windows.Width = 340;
        windows.DropDownStyle = ComboBoxStyle.DropDownList;
        source.Controls.Add(windows);
        findGame = Btn(source, "Find MapleStory", FindGame);
        refresh = Btn(source, "Refresh", Reload);
        var calibration = Row();
        layout.Controls.Add(calibration);
        fields.DropDownStyle = ComboBoxStyle.DropDownList;
        fields.Items.AddRange(Data.Fields);
        fields.SelectedIndex = 2;
        fields.Width = 140;
        calibration.Controls.Add(fields);
        select = Btn(calibration, "Select text region", SelectRegion);
        remove = Btn(calibration, "Remove region",
                     () =>
                     {
                         profile.regions.Remove(Field);
                         SaveProfile();
                         ShowRegions();
                     });
        layout.Controls.Add(actions);
        actions.AutoSize = true;
        actions.Dock = DockStyle.Fill;
        start = Btn(actions, "Start session", Start);
        stop = Btn(actions, "Stop", Stop);
        scan = Btn(actions, "Read shop listing", async () => await ScanShop());
        Btn(actions, "Open data folder", () => Process.Start("explorer.exe", Data.Root));
        stop.Enabled = false;
        var info = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        status.AutoSize = totals.AutoSize = true;
        status.MaximumSize = new Size(900, 0);
        info.Controls.Add(status);
        info.Controls.Add(totals);
        layout.Controls.Add(info);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        layout.Controls.Add(tabs);
        AddTab(tabs, "Current readings", readings, new[] { "Field", "Capture region (pixels)", "Latest OCR text" });
        AddTab(tabs, "Map visits", visits,
               new[] { "Map", "Started (UTC)", "Minutes", "EXP gained", "EXP / hour", "Peak EXP / min",
                       "Mesos gained", "Mesos spent", "Net mesos", "HP pots", "MP pots", "HP lost", "HP restored",
                       "MP spent", "MP restored", "Kills", "Item pickups" });
        AddTab(tabs, "Quest timeline", quests, new[] { "Stage (OCR)", "Map", "First seen (UTC)" });
        var monsterTab = new TabPage("Visible monsters");
        tabs.TabPages.Add(monsterTab);
        var monsterLayout =
            new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(8) };
        monsterLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        monsterLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        monsterLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        monsterTab.Controls.Add(monsterLayout);
        var monsterHelp =
            new Label { AutoSize = true,
                        Text = "Enter monster names, one per line. Select a scan area covering the map view and " +
                               "monster nameplates. Matching visible nameplates are counted locally." };
        monsterHelp.MaximumSize = new Size(850, 0);
        monsterLayout.Controls.Add(monsterHelp);
        var monsterControls = Row();
        monsterLayout.Controls.Add(monsterControls);
        monsterNames.Multiline = true;
        monsterNames.ScrollBars = ScrollBars.Vertical;
        monsterNames.Width = 280;
        monsterNames.Height = 58;
        monsterControls.Controls.Add(monsterNames);
        monsterSelect = Btn(monsterControls, "Select scan area", () => SelectRegion("Monster scan area"));
        monsterSave = Btn(monsterControls, "Save monster list", SaveMonsterNames);
        monsters.Dock = DockStyle.Fill;
        monsters.View = View.Details;
        monsters.FullRowSelect = true;
        foreach (string column in new[] { "Monster", "Visible now", "Last seen (UTC)", "Last position (pixels)" })
            monsters.Columns.Add(column, column == "Monster" ? 220 : 180);
        monsterLayout.Controls.Add(monsters);
        var eventTab = new TabPage("Drops & kills");
        tabs.TabPages.Add(eventTab);
        var eventLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(8) };
        eventLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        eventLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        eventLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        eventTab.Controls.Add(eventLayout);
        var eventHelp = new Label
        {
            AutoSize = true,
            Text = "Calibrate Loot feed to pickup messages for item and meso receipts. This does not count untouched ground sprites. For visual kills, choose a local folder of transparent PNG death frames exported from your own client files; put each mob's die frames in a subfolder named exactly like the monster."
        };
        eventHelp.MaximumSize = new Size(850, 0);
        eventLayout.Controls.Add(eventHelp);
        var eventControls = Row();
        eventLayout.Controls.Add(eventControls);
        lootFeedButton = Btn(eventControls, "Select loot feed", () => SelectRegion("Loot feed"));
        deathFolderButton = Btn(eventControls, "Choose death-frame folder", ChooseDeathFolder);
        deathFolderSummary.AutoSize = true;
        eventControls.Controls.Add(deathFolderSummary);
        events.Dock = DockStyle.Fill;
        events.View = View.Details;
        events.FullRowSelect = true;
        foreach (string column in new[] { "Event", "Monster or item", "Map", "Time (UTC)", "Evidence" })
            events.Columns.Add(column, column == "Evidence" ? 340 : 150);
        eventLayout.Controls.Add(events);
        AddTab(tabs, "Sessions", history,
               new[] { "Session file", "Tracked minutes", "EXP gained", "EXP / hour", "Mesos gained", "Mesos spent",
                       "Net mesos", "HP lost", "HP pots", "MP spent", "MP pots", "Kills", "Item pickups" });
        AddTab(tabs, "Personal market", shops, new[] { "Item", "Asking price", "Observed (UTC)" });
        var market = (TabPage)shops.Parent;
        var marketLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        market.Controls.Remove(shops);
        market.Controls.Add(marketLayout);
        marketLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        marketLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        marketLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var filter = Row();
        marketLayout.Controls.Add(filter);
        filter.Controls.Add(new Label { Text = "Item filter", AutoSize = true });
        filter.Controls.Add(itemSearch);
        filter.Controls.Add(new Label { Text = "Price ceiling", AutoSize = true });
        filter.Controls.Add(priceLimit);
        inspect = Btn(filter, "Read inventory item", async () => await InspectItem());
        priceSummary.AutoSize = true;
        marketLayout.Controls.Add(priceSummary);
        marketLayout.Controls.Add(shops);
        itemSearch.TextChanged += (s, e) => LoadMarket();
        priceLimit.TextChanged += (s, e) => LoadMarket();
        try
        {
            if (File.Exists(settings))
                profile = Data.Json.Deserialize<Profile>(File.ReadAllText(settings)) ?? new Profile();
        }
        catch
        {
            Warn("Saved regions could not be loaded. Select them again.");
        }
        engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (profile.monsterNames == null)
            profile.monsterNames = new List<string>();
        monsterNames.Text = string.Join(Environment.NewLine, profile.monsterNames);
        Reload();
        ShowRegions();
        LoadHistory();
        ShowDeathFolder();
        if (engine == null)
            status.Text = "Install a Windows OCR language in Settings before tracking.";
        else
            status.Text = "Choose your game window, then select a text region for each field you want to track.";
        timer.Interval = 1200;
        timer.Tick += async (s, e) => await Tick();
        visionTimer.Interval = 150;
        visionTimer.Tick += async (s, e) => await VisionTick();
        FormClosing += (s, e) =>
        {
            if (running)
                Stop();
            if (deathLibrary != null)
                deathLibrary.Dispose();
        };
    }
    string Field
    {
        get {
            return fields.SelectedItem.ToString();
        }
    }
    static FlowLayoutPanel Row()
    {
        return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
    }
    static Button Btn(FlowLayoutPanel row, string text, Action act)
    {
        var b = new Button { Text = text, AutoSize = true };
        row.Controls.Add(b);
        b.Click += (s, e) =>
        {
            try
            {
                act();
            }
            catch (Exception ex)
            {
                Warn(ex.Message);
            }
        };
        return b;
    }
    static void Warn(string text)
    {
        MessageBox.Show(text, "Maple Session Ledger");
    }
    static void AddTab(TabControl tabs, string name, ListView list, string[] cols)
    {
        var t = new TabPage(name);
        tabs.TabPages.Add(t);
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        foreach (string c in cols)
            list.Columns.Add(c, c == "Session file" ? 280 : c == "Latest OCR text" ? 300 : 140);
        t.Controls.Add(list);
    }
    void Reload()
    {
        var previousWindow = windows.SelectedItem as GameWindow;
        IntPtr previous = previousWindow == null ? IntPtr.Zero : previousWindow.Handle;
        windows.Items.Clear();
        foreach (var w in global::Capture.Windows())
            windows.Items.Add(w);
        int selection = Enumerable.Range(0, windows.Items.Count)
                            .Where(i => ((GameWindow)windows.Items[i]).Handle == previous)
                            .DefaultIfEmpty(-1)
                            .First();
        if (selection < 0)
        {
            var game = global::Capture.FindMapleStory(
                Enumerable.Range(0, windows.Items.Count).Select(i => (GameWindow)windows.Items[i]).ToList());
            if (game != null)
                selection = Enumerable.Range(0, windows.Items.Count)
                                .Where(i => ((GameWindow)windows.Items[i]).Handle == game.Handle)
                                .DefaultIfEmpty(-1)
                                .First();
        }
        if (selection < 0 && windows.Items.Count > 0)
            selection = 0;
        if (selection >= 0)
            windows.SelectedIndex = selection;
    }
    void FindGame()
    {
        Reload();
        var game = global::Capture.FindMapleStory(
            Enumerable.Range(0, windows.Items.Count).Select(i => (GameWindow)windows.Items[i]).ToList());
        if (game == null)
        {
            status.Text = "No MapleStory window was detected. Refresh, then choose it from the window list.";
            return;
        }
        windows.SelectedItem = game;
        status.Text = "Selected " + game.Title + ".";
    }
    GameWindow Selected()
    {
        var w = windows.SelectedItem as GameWindow;
        if (w == null)
            throw new Exception("Choose a window first.");
        return w;
    }
    void SaveProfile()
    {
        var tmp = settings + ".tmp";
        File.WriteAllText(tmp, Data.Json.Serialize(profile));
        if (File.Exists(settings))
            File.Replace(tmp, settings, null);
        else
            File.Move(tmp, settings);
    }
    void SelectRegion()
    {
        SelectRegion(Field);
    }
    void SelectRegion(string field)
    {
        using (var f = global::Capture.Frame(Selected())) using (var p = new RegionPicker(f, field))
        {
            if (p.ShowDialog() != DialogResult.OK)
                return;
            if (profile.regions.Count > 0 && (profile.width != f.Width || profile.height != f.Height))
            {
                if (MessageBox.Show("Replace the regions for the old window size?", "New layout",
                                    MessageBoxButtons.OKCancel) != DialogResult.OK)
                    return;
                profile.regions.Clear();
            }
            profile.width = f.Width;
            profile.height = f.Height;
            var r = p.Selection;
            profile.regions[field] = new[] { r.X, r.Y, r.Width, r.Height };
            SaveProfile();
            ShowRegions();
        }
    }
    List<string> ParsedMonsterNames()
    {
        return monsterNames.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
    void SaveMonsterNames()
    {
        profile.monsterNames = ParsedMonsterNames();
        SaveProfile();
        if (!running)
            LoadDeathLibrary();
        status.Text = profile.monsterNames.Count + " monster name(s) saved on this PC.";
    }
    void ChooseDeathFolder()
    {
        using (var picker = new FolderBrowserDialog())
        {
            picker.Description = "Choose a local folder containing <monster name>\\die_*.png exported from your own client files.";
            if (Directory.Exists(profile.deathTemplateFolder))
                picker.SelectedPath = profile.deathTemplateFolder;
            if (picker.ShowDialog(this) != DialogResult.OK)
                return;
            profile.deathTemplateFolder = picker.SelectedPath;
            SaveProfile();
            LoadDeathLibrary();
            ShowDeathFolder();
        }
    }
    void ShowDeathFolder()
    {
        if (deathFolderSummary == null)
            return;
        int count = deathLibrary == null ? 0 : deathLibrary.Count;
        deathFolderSummary.Text = count == 0 ? "No local death frames loaded." : count + " local frame(s) loaded.";
    }
    void LoadDeathLibrary()
    {
        if (deathLibrary != null)
            deathLibrary.Dispose();
        deathLibrary = DeathAnimationLibrary.Load(profile.deathTemplateFolder, profile.monsterNames);
        ShowDeathFolder();
    }
    static string NormalizeLabel(string text)
    {
        return new string((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }
    async Task<List<object>> ReadMonsterSightings(Bitmap frame)
    {
        if (profile.monsterNames == null || profile.monsterNames.Count == 0 ||
            !profile.regions.ContainsKey("Monster scan area"))
            return new List<object>();
        var area = profile.regions["Monster scan area"];
        var lines = await global::Capture.ReadWords(frame, new Rectangle(area[0], area[1], area[2], area[3]), engine);
        var sightings = new List<object>();
        var usedTracks = new HashSet<int>();
        DateTime now = DateTime.UtcNow;
        foreach (var name in profile.monsterNames)
        {
            string wanted = NormalizeLabel(name);
            var matches = lines.Where(line => NormalizeLabel(line.Text).Contains(wanted)).ToList();
            foreach (var match in matches)
            {
                var prior = targetTracks.Values
                    .Where(t => !t.KillCounted && !usedTracks.Contains(t.Id) &&
                                string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) &&
                                (now - t.LastSeenUtc).TotalSeconds <= 3)
                    .Select(t => new { track = t,
                                       distance = Math.Abs((t.Nameplate.Left + t.Nameplate.Width / 2) -
                                                           (match.Bounds.Left + match.Bounds.Width / 2)) +
                                                   Math.Abs(t.Nameplate.Top - match.Bounds.Top) })
                    .Where(x => x.distance <= 180)
                    .OrderBy(x => x.distance)
                    .FirstOrDefault();
                MonsterTrack track = prior == null ? new MonsterTrack { Id = nextTrackId++, Name = name } : prior.track;
                track.Nameplate = match.Bounds;
                track.LastSeenUtc = track.MatchedUtc = now;
                if (prior == null)
                    targetTracks[track.Id] = track;
                usedTracks.Add(track.Id);
                sightings.Add(new { name, id = track.Id, x = match.Bounds.X + match.Bounds.Width / 2,
                                    y = match.Bounds.Y + match.Bounds.Height / 2, text = match.Text });
            }
            int count = matches.Count;
            var mostRecent = matches.OrderByDescending(line => line.Bounds.Bottom).FirstOrDefault();
            string position = mostRecent == null ? "" : mostRecent.Bounds.X + ", " + mostRecent.Bounds.Y;
            string utc = count == 0 ? "" : DateTime.UtcNow.ToString("o");
            var existing = monsters.Items.Cast<ListViewItem>().FirstOrDefault(item => item.Text == name);
            if (existing == null)
            {
                existing = new ListViewItem(new[] { name, count.ToString(), utc, position });
                monsters.Items.Add(existing);
            }
            else
            {
                existing.SubItems[1].Text = count.ToString();
                if (count > 0)
                {
                    existing.SubItems[2].Text = utc;
                    existing.SubItems[3].Text = position;
                }
            }
        }
        foreach (int id in targetTracks.Where(pair => (now - pair.Value.LastSeenUtc).TotalSeconds > 5)
                                       .Select(pair => pair.Key).ToList())
            targetTracks.Remove(id);
        ShowDeathFolder();
        return sightings;
    }
    void ShowRegions()
    {
        readings.Items.Clear();
        foreach (var kv in profile.regions)
            readings.Items.Add(new ListViewItem(new[] { kv.Key, string.Join(", ", kv.Value), "" }));
    }
    void EnabledState()
    {
        windows.Enabled = refresh.Enabled = findGame.Enabled = remove.Enabled = select.Enabled = start.Enabled =
            scan.Enabled = inspect.Enabled = monsterSelect.Enabled = monsterSave.Enabled = !running && !busy;
        monsterNames.Enabled = !running && !busy;
        if (lootFeedButton != null)
            lootFeedButton.Enabled = !running && !busy;
        if (deathFolderButton != null)
            deathFolderButton.Enabled = !running && !busy;
        stop.Enabled = running;
    }
    void Start()
    {
        if (busy)
            return;
        if (engine == null)
            throw new Exception("A Windows OCR language is required.");
        if (!profile.regions.Keys.Any(k => !k.StartsWith("Shop") && k != "Inventory item"))
            throw new Exception("Select at least one training text region first.");
        profile.monsterNames = ParsedMonsterNames();
        if (profile.monsterNames.Count > 0 && !profile.regions.ContainsKey("Monster scan area"))
            throw new Exception("Select a monster scan area before tracking monster names.");
        SaveProfile();
        LoadDeathLibrary();
        target = Selected();
        targetTracks.Clear();
        nextTrackId = 1;
        previousLootLines.Clear();
        killCount = itemDropCount = 0;
        file = Path.Combine(Data.Root, "session-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" +
                                           Guid.NewGuid().ToString("N").Substring(0, 8) + ".jsonl");
        Data.Append(file, new { type = "start", utc = DateTime.UtcNow.ToString("o"), schema = 3,
                                regions = profile.regions, monsterNames = profile.monsterNames,
                                deathTemplateFolder = profile.deathTemplateFolder });
        metrics.Clear();
        foreach (string k in new[] { "EXP", "EXP %", "Mesos", "HP potions", "MP potions" })
            metrics[k] = new Metric();
        resources.Clear();
        resources["HP"] = new ResourceMetric();
        resources["MP"] = new ResourceMetric();
        seconds = 0;
        map = stage = level = pendingMap = pendingLevel = "";
        Break();
        running = true;
        generation++;
        EnabledState();
        timer.Start();
        if (deathLibrary != null && deathLibrary.Count > 0)
            visionTimer.Start();
        status.Text = "Tracking when the selected game is in front.";
        totals.Text = "Waiting for confirmed readings.";
        ShowDeathFolder();
    }
    void Break()
    {
        previousTick = -1;
        foreach (var m in metrics.Values)
            m.Break();
        foreach (var r in resources.Values)
            r.Break();
        targetTracks.Clear();
        pendingLevel = pendingMap = "";
    }
    void Stop()
    {
        running = false;
        generation++;
        timer.Stop();
        visionTimer.Stop();
        EnabledState();
        if (metrics.Count > 0)
            Data.Append(file, CurrentSnapshot(new Dictionary<string, string>()));
        Data.Append(file, new { type = "stop", utc = DateTime.UtcNow.ToString("o"), kills = killCount,
                                itemDrops = itemDropCount });
        status.Text = "Stopped. Session saved on this PC.";
        LoadHistory();
    }
    async Task<string> Read(Bitmap f, string key)
    {
        var a = profile.regions[key];
        return await global::Capture.Read(f, new Rectangle(a[0], a[1], a[2], a[3]), engine);
    }
    void CheckSize(Bitmap f)
    {
        if (f.Width != profile.width || f.Height != profile.height)
            throw new Exception("Window size changed. Stop and select regions for this size.");
    }
    void AddEvent(LedgerEvent item)
    {
        if (item == null)
            return;
        var row = new ListViewItem(new[] { item.type ?? "", item.name ?? "", item.map ?? "", item.utc ?? "",
                                          item.detail ?? "" });
        if (item.confidence != null)
            row.SubItems[4].Text += " (" + item.confidence + ")";
        events.Items.Insert(0, row);
        while (events.Items.Count > 1000)
            events.Items.RemoveAt(events.Items.Count - 1);
        if (!string.IsNullOrEmpty(file))
            Data.Append(file, new { type = item.type, name = item.name, map = item.map, utc = item.utc,
                                    detail = item.detail, confidence = item.confidence, x = item.x, y = item.y });
    }
    void ReadLootFeed(Dictionary<string, string> raw)
    {
        string text;
        if (!raw.TryGetValue("Loot feed", out text))
        {
            previousLootLines.Clear();
            return;
        }
        var parsed = LootParser.Parse(text);
        var current = parsed.GroupBy(x => x.text, StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var group in parsed.GroupBy(x => x.text, StringComparer.OrdinalIgnoreCase))
        {
            int oldCount;
            previousLootLines.TryGetValue(group.Key, out oldCount);
            foreach (var line in group.Skip(oldCount))
            {
                if (line.type == "Item pickup")
                    itemDropCount++;
                AddEvent(new LedgerEvent { type = line.type, name = line.text, map = map,
                                           utc = DateTime.UtcNow.ToString("o"),
                                           detail = "OCR from selected loot-message area",
                                           confidence = "text" });
            }
        }
        previousLootLines = current;
    }
    Reading CurrentSnapshot(Dictionary<string, string> raw)
    {
        return new Reading { utc = DateTime.UtcNow.ToString("o"), map = map, stage = stage, seconds = seconds,
                             expGain = metrics["EXP"].Gain, percentGain = metrics["EXP %"].Gain,
                             percentNow = metrics["EXP %"].Last, mesosGain = metrics["Mesos"].Gain,
                             mesosSpent = metrics["Mesos"].Spent,
                             mesosNet = metrics["Mesos"].Gain - metrics["Mesos"].Spent,
                             hpUsed = metrics["HP potions"].Spent, mpUsed = metrics["MP potions"].Spent,
                             hpLost = resources["HP"].Lost, hpRestored = resources["HP"].Restored,
                             mpSpent = resources["MP"].Lost, mpRestored = resources["MP"].Restored,
                             kills = killCount, itemDrops = itemDropCount, raw = raw };
    }
    async Task VisionTick()
    {
        if (!running || visionBusy || deathLibrary == null || deathLibrary.Count == 0 || targetTracks.Count == 0)
            return;
        if (global::Capture.GetForegroundWindow() != target.Handle)
            return;
        DateTime now = DateTime.UtcNow;
        var candidates = targetTracks.Values.Where(t => !t.KillCounted && (now - t.LastSeenUtc).TotalSeconds <= 2.5)
                                           .Select(t => new MonsterTrack { Id = t.Id, Name = t.Name,
                                                                           Nameplate = t.Nameplate,
                                                                           LastSeenUtc = t.LastSeenUtc,
                                                                           KillCounted = t.KillCounted })
                                           .ToList();
        if (candidates.Count == 0)
            return;
        visionBusy = true;
        int g = generation;
        try
        {
            ScreenPixels pixels = await Task.Run(() =>
            {
                using (var image = global::Capture.Frame(target))
                {
                    CheckSize(image);
                    return new ScreenPixels(image);
                }
            });
            var matches = await Task.Run(() =>
            {
                var found = new List<Tuple<int, string, double, int, int>>();
                foreach (var track in candidates)
                {
                    double confidence;
                    Point hit;
                    if (deathLibrary.TryMatch(pixels, track, out confidence, out hit))
                        found.Add(Tuple.Create(track.Id, track.Name, confidence, hit.X, hit.Y));
                }
                return found;
            });
            if (g != generation || !running || global::Capture.GetForegroundWindow() != target.Handle)
                return;
            var claimedAreas = new List<Tuple<string, int, int>>();
            foreach (var match in matches.OrderByDescending(m => m.Item3))
            {
                MonsterTrack track;
                if (!targetTracks.TryGetValue(match.Item1, out track) || track.KillCounted)
                    continue;
                bool duplicate = claimedAreas.Any(area =>
                    string.Equals(area.Item1, match.Item2, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(area.Item2 - match.Item4) <= 55 && Math.Abs(area.Item3 - match.Item5) <= 70);
                if (duplicate)
                {
                    track.KillCounted = true;
                    continue;
                }
                claimedAreas.Add(Tuple.Create(match.Item2, match.Item4, match.Item5));
                track.KillCounted = true;
                killCount++;
                AddEvent(new LedgerEvent { type = "Visual kill", name = match.Item2, map = map,
                                           utc = DateTime.UtcNow.ToString("o"),
                                           detail = "Local death-frame match near the last nameplate",
                                           confidence = (100 * match.Item3).ToString("N0") + "%",
                                           x = match.Item4, y = match.Item5 });
            }
            ShowDeathFolder();
        }
        catch
        {
            // Visual matching is optional; an unavailable frame should not interrupt HUD tracking.
        }
        finally
        {
            visionBusy = false;
        }
    }
    async Task Tick()
    {
        if (!running || busy)
            return;
        int g = generation;
        busy = true;
        try
        {
            if (global::Capture.GetForegroundWindow() != target.Handle)
            {
                Break();
                status.Text = "Paused while another window is in front.";
                return;
            }
            var raw = new Dictionary<string, string>();
            using (var f = global::Capture.Frame(target))
            {
                CheckSize(f);
                foreach (string k in profile.regions.Keys.Where(k => !k.StartsWith("Shop") && k != "Inventory item" &&
                                                                     k != "Monster scan area"))
                    raw[k] = await Read(f, k);
                var sightings = await ReadMonsterSightings(f);
                if (profile.monsterNames != null && profile.monsterNames.Count > 0)
                    Data.Append(file,
                                new { type = "visible_monsters", utc = DateTime.UtcNow.ToString("o"), map, sightings });
            }
            if (g != generation || !running)
                return;
            if (global::Capture.GetForegroundWindow() != target.Handle)
            {
                Break();
                return;
            }
            foreach (ListViewItem it in readings.Items)
                if (raw.ContainsKey(it.Text))
                    it.SubItems[2].Text = raw[it.Text];
            long now = watch.ElapsedMilliseconds;
            if (previousTick >= 0 && now - previousTick <= 5000)
                seconds += (now - previousTick) / 1000.0;
            else
                Break();
            previousTick = now;
            string s;
            if (raw.TryGetValue("Map", out s))
            {
                if (s.Length > 0 && s == pendingMap)
                    map = s;
                pendingMap = s;
            }
            if (raw.TryGetValue("Level", out s))
            {
                var n = Data.Number(s);
                if (n.HasValue && n > 0 && n <= 300)
                {
                    s = n.ToString();
                    if (s == pendingLevel && s != level)
                    {
                        metrics["EXP"].Break();
                        metrics["EXP %"].Break();
                        level = s;
                    }
                    pendingLevel = s;
                }
            }
            if (raw.TryGetValue("Quest stage", out s) && s.Length > 0)
                stage = s;
            foreach (var kv in metrics)
                if (raw.TryGetValue(kv.Key, out s))
                {
                    if (kv.Key == "EXP %")
                    {
                        var percent = Percent.Parse(s);
                        s = percent.HasValue ? percent.Value.ToString() : "";
                    }
                    kv.Value.Update(s, false);
                }
            foreach (var kv in resources)
                if (raw.TryGetValue(kv.Key, out s))
                    kv.Value.Update(s, false);
            ReadLootFeed(raw);
            var r = CurrentSnapshot(raw);
            Data.Append(file, r);
            status.Text = "Tracking " + target.Title + "  |  " + Path.GetFileName(file);
            var parts = new List<string>();
            if (metrics["EXP"].Last.HasValue)
                parts.Add(string.Format("EXP +{0:N0}  ({1:N0}/hour)", r.expGain,
                                        seconds > 0 ? r.expGain * 3600 / seconds : 0));
            if (metrics["Mesos"].Last.HasValue)
                parts.Add(string.Format("Mesos +{0:N0} / spent {1:N0} (net {2:N0})",
                                        r.mesosGain, r.mesosSpent, r.mesosNet));
            if (metrics["HP potions"].Last.HasValue)
                parts.Add(string.Format("HP -{0:N0} / +{1:N0}; pots {2:N0}", r.hpLost, r.hpRestored, r.hpUsed));
            if (metrics["MP potions"].Last.HasValue)
                parts.Add(string.Format("MP -{0:N0} / +{1:N0}; pots {2:N0}", r.mpSpent, r.mpRestored, r.mpUsed));
            if (profile.monsterNames.Count > 0)
                parts.Add(string.Format("Kills {0} | item pickup notices {1}", r.kills, r.itemDrops));
            totals.Text = string.Join("   •   ", parts);
            if (r.percentNow.HasValue && seconds > 0)
            {
                double rate = r.percentGain * 36.0 / seconds;
                totals.Text += string.Format("   •   {0:N2}% / hour", rate);
                if (rate > 0 && r.percentNow.HasValue)
                    totals.Text +=
                        string.Format("   •   ETA {0:N0} min", (100 - r.percentNow.Value / 100.0) * 60 / rate);
            }
            ShowDeathFolder();
        }
        catch (Exception ex)
        {
            Break();
            status.Text = "Tracking paused: " + ex.Message;
        }
        finally
        {
            busy = false;
            EnabledState();
        }
    }
    async Task ScanShop()
    {
        if (busy || running)
            return;
        busy = true;
        EnabledState();
        try
        {
            if (engine == null || !profile.regions.ContainsKey("Shop item") ||
                !profile.regions.ContainsKey("Shop price"))
                throw new Exception("Select Shop item and Shop price regions on the same listing first.");
            string item, price;
            using (var f = global::Capture.Frame(Selected()))
            {
                CheckSize(f);
                item = await Read(f, "Shop item");
                price = await Read(f, "Shop price");
            }
            var n = Data.Number(price);
            if (!n.HasValue || item.Length == 0)
                throw new Exception("Could not read the item and price. Check the selected regions.");
            if (MessageBox.Show("Save " + item + " at " + n.Value.ToString("N0") + " mesos to your personal index?",
                                "Confirm listing", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                Data.Append(shopFile, new { item = item, price = n.Value, utc = DateTime.UtcNow.ToString("o") });
                LoadHistory();
            }
        }
        catch (Exception ex)
        {
            Warn(ex.Message);
        }
        finally
        {
            busy = false;
            EnabledState();
        }
    }
    void LoadHistory()
    {
        history.Items.Clear();
        shops.Items.Clear();
        visits.Items.Clear();
        quests.Items.Clear();
        events.Items.Clear();
        foreach (var path in Directory.GetFiles(Data.Root, "session-*.jsonl").OrderByDescending(p => p))
        {
            Reading last = null;
            MapVisit visit = null;
            var trip = new List<MapVisit>();
            string lastStage = "";
            foreach (var line in File.ReadLines(path))
            {
                if (line.Contains("\"type\":\"Visual kill\"") || line.Contains("\"type\":\"Item pickup\"") ||
                    line.Contains("\"type\":\"Meso pickup\""))
                {
                    try
                    {
                        var item = Data.Json.Deserialize<LedgerEvent>(line);
                        AddHistoryEvent(item);
                    }
                    catch (ArgumentException)
                    {
                    }
                    continue;
                }
                if (!line.Contains("\"expGain\""))
                    continue;
                try
                {
                    var next = Data.Json.Deserialize<Reading>(line);
                    if (!string.IsNullOrEmpty(next.map))
                    {
                        if (visit == null || visit.name != next.map)
                        {
                            visit = new MapVisit { name = next.map, utc = next.utc };
                            trip.Add(visit);
                        }
                        else if (last != null)
                            visit.Add(last, next);
                    }
                    if (!string.IsNullOrEmpty(next.stage) && next.stage != lastStage)
                    {
                        quests.Items.Add(new ListViewItem(new[] { next.stage, next.map, next.utc }));
                        lastStage = next.stage;
                    }
                    last = next;
                }
                catch (ArgumentException)
                {
                }
            }
            foreach (var v in trip)
                visits.Items.Add(new ListViewItem(
                    new[] { v.name, v.utc, (v.seconds / 60).ToString("N1"), v.exp.ToString("N0"),
                            (v.seconds > 0 ? 3600 * v.exp / v.seconds : 0).ToString("N0"), v.peak.ToString("N0"),
                            v.mesosGain.ToString("N0"), v.mesosSpent.ToString("N0"),
                            (v.mesosGain - v.mesosSpent).ToString("N0"), v.hp.ToString(), v.mp.ToString(),
                            v.hpLost.ToString("N0"), v.hpRestored.ToString("N0"), v.mpSpent.ToString("N0"),
                            v.mpRestored.ToString("N0"), v.kills.ToString(), v.drops.ToString() }));
            if (last != null)
                history.Items.Add(new ListViewItem(
                    new[] { Path.GetFileName(path), (last.seconds / 60).ToString("N1"), last.expGain.ToString("N0"),
                            (last.seconds > 0 ? last.expGain * 3600 / last.seconds : 0).ToString("N0"),
                            last.mesosGain.ToString("N0"), last.mesosSpent.ToString("N0"),
                            last.mesosNet.ToString("N0"), last.hpLost.ToString("N0"), last.hpUsed.ToString(),
                            last.mpSpent.ToString("N0"), last.mpUsed.ToString(), last.kills.ToString(),
                            last.itemDrops.ToString() }));
        }
        LoadMarket();
    }
    void AddHistoryEvent(LedgerEvent item)
    {
        if (item == null)
            return;
        events.Items.Add(new ListViewItem(new[] { item.type ?? "", item.name ?? "", item.map ?? "", item.utc ?? "",
                                                 (item.detail ?? "") +
                                                     (item.confidence == null ? "" : " (" + item.confidence + ")") }));
    }
    void LoadMarket()
    {
        shops.Items.Clear();
        var prices = new List<long>();
        var ceiling = Data.Number(priceLimit.Text);
        if (priceLimit.Text.Trim().Length > 0 && ceiling == null)
        {
            priceSummary.Text = "Enter a whole meso amount.";
            return;
        }
        if (File.Exists(shopFile))
            foreach (var line in File.ReadLines(shopFile))
            {
                try
                {
                    var r = Data.Json.Deserialize<Dictionary<string, object>>(line);
                    var item = r["item"].ToString();
                    var value = Convert.ToInt64(r["price"]);
                    if (item.IndexOf(itemSearch.Text.Trim(), StringComparison.OrdinalIgnoreCase) < 0 ||
                        (ceiling.HasValue && value > ceiling.Value))
                        continue;
                    prices.Add(value);
                    shops.Items.Insert(0, new ListViewItem(new[] { item, value.ToString("N0"), r["utc"].ToString() }));
                }
                catch (ArgumentException)
                {
                }
            }
        priceSummary.Text = prices.Count == 0 ? "No matching local observations."
                                              : string.Format("{0} observations | Lowest {1:N0} | Highest {2:N0} mesos",
                                                              prices.Count, prices.Min(), prices.Max());
    }
    async Task InspectItem()
    {
        if (running || busy)
            return;
        busy = true;
        EnabledState();
        try
        {
            if (engine == null || !profile.regions.ContainsKey("Inventory item"))
                throw new Exception("Select the item-name region of your inventory tooltip first.");
            using (var f = global::Capture.Frame(Selected()))
            {
                CheckSize(f);
                itemSearch.Text = await Read(f, "Inventory item");
            }
        }
        catch (Exception ex)
        {
            Warn(ex.Message);
        }
        finally
        {
            busy = false;
            EnabledState();
        }
    }
}
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        global::Capture.SetProcessDPIAware();
        if (args.Length == 5 && args[0] == "--ocr-check")
        {
            using (var b = new Bitmap(args[1]))
            {
                var n = args[2].Split(',').Select(int.Parse).ToArray();
                var raw =
                    global::Capture
                        .Read(b, new Rectangle(n[0], n[1], n[2], n[3]), OcrEngine.TryCreateFromUserProfileLanguages())
                        .GetAwaiter()
                        .GetResult();
                File.WriteAllText(args[3], raw);
                return raw == args[4] ? 0 : 1;
            }
        }
        if (args.Contains("--self-test"))
        {
            try
            {
                if (Percent.Parse("(76.79%]") != 7679 || Percent.Parse("100.01%") != null)
                    throw new Exception("percent");
                if (Data.Number("1,234 [12.5%]") != 1234 || Data.Number("1O") != null)
                    throw new Exception("number");
                var m = new Metric();
                foreach (var v in new[] { "10", "10", "99", "9", "9", "4", "4" })
                    m.Update(v, false);
                m.Break();
                m.Update("1", false);
                m.Update("1", false);
                if (m.Spent != 6 || m.Gain != 0)
                    throw new Exception("metric");
                using (var form = new Form())
                {
                    form.BackColor = Color.White;
                    form.Paint += (sender, paint) =>
                    {
                        using (var font = new Font("Consolas", 20))
                            paint.Graphics.DrawString("12345", font, Brushes.Black, 12, 8);
                    };
                    form.Show();
                    form.Refresh();
                    Application.DoEvents();
                    using (var f = global::Capture.Frame(
                               new GameWindow { Handle = form.Handle, Pid = (uint)Process.GetCurrentProcess().Id }))
                    {
                        if (f.Width != form.ClientSize.Width)
                            throw new Exception("capture size");
                        var raw = Task.Run(() => global::Capture.Read(f, new Rectangle(0, 0, 200, 55),
                                                                      OcrEngine.TryCreateFromUserProfileLanguages()))
                                      .GetAwaiter()
                                      .GetResult();
                        if (Data.Number(raw) != 12345)
                            throw new Exception("Capture OCR read [" + raw + "]");
                    }
                    form.Close();
                }
                System.Threading.SynchronizationContext.SetSynchronizationContext(null);
                using (var b = new Bitmap(200, 55)) using (var g = Graphics.FromImage(b)) using (
                    var font = new Font("Consolas", 20))
                {
                    g.Clear(Color.White);
                    g.DrawString("12345", font, Brushes.Black, 12, 8);
                    var e = OcrEngine.TryCreateFromUserProfileLanguages();
                    if (e == null)
                        throw new Exception("Missing OCR engine");
                    var raw = global::Capture.Read(b, new Rectangle(0, 0, 200, 55), e).GetAwaiter().GetResult();
                    if (Data.Number(raw) != 12345)
                        throw new Exception("OCR read [" + raw + "]");
                }
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "maple-ledger-selftest.txt"), ex.ToString());
                return 1;
            }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Ledger());
        return 0;
    }
}
