using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PokoHex.Core;

namespace PokoHex;

public partial class MapEditor : UserControl
{
    private SaveFolder? SAV;
    private StageSave? Stage;
    private MapPart? SelectedPart;
    private bool Loading;
    private int SelectedArea = -1;
    private int Chunk;
    private MapInterior? Interior => CB_Interior.SelectedItem as MapInterior;
    private int HighlightedVillagerIndex = -1;
    private sealed record MapEntry(MapPart Part, string Text);
    private sealed record VillagerMapEntry(Villager Villager, string Text);

    public MapEditor() => InitializeComponent();

    public bool HasChanges => Stage != null && SelectedPart != null && CB_Item.SelectedItem is ItemInfo item &&
        (item.Value != SelectedPart.Variation || NUD_X.Value != SelectedPart.X || NUD_Y.Value != SelectedPart.Y ||
         NUD_Z.Value != SelectedPart.Z || CB_Direction.SelectedIndex != SelectedPart.Direction);

    public void LoadSave(SaveFolder save)
    {
        SAV = save;
        Stage = null;
        SelectedPart = null;
        Loading = true;
        HighlightedVillagerIndex = -1;
        TB_Search.Clear();
        BindAreas();
        CB_Area.SelectedIndex = save.StageIds.Length == 0 ? -1 : 0;
        SelectedArea = CB_Area.SelectedIndex;
        Loading = false;
        LoadArea();
        LoadVillagers();
    }

    private static string GetAreaName(int area)
    {
        var names = GameInfo.Strings.arealist;
        return (uint)area < names.Length && names[area].Length != 0 ? $"{names[area]} ({area})" : $"Area {area}";
    }

    private static string GetItemName(ushort item)
    {
        var names = GameInfo.Strings.itemlist;
        return item != 0 && item < names.Length && names[item].Length != 0 ? names[item] : $"Item {item:D4}";
    }

    private void BindAreas()
    {
        CB_Area.Items.Clear();
        if (SAV != null)
        {
            foreach (var area in SAV.StageIds)
                CB_Area.Items.Add(GetAreaName(area));
        }
    }

    public bool NavigateToHome(int areaId, short x, short y, short z)
    {
        if (SAV == null)
            return false;
        var areaIndex = Array.IndexOf(SAV.StageIds, areaId);
        if (areaIndex < 0 || x < 0 || z < 0)
            return false;

        if (CB_Area.SelectedIndex != areaIndex)
            CB_Area.SelectedIndex = areaIndex;
        else if (Stage == null)
            LoadArea();

        if (Stage == null)
            return false;

        var chunk = ((z >> 5) << 6) | (x >> 5);
        var chunkIndex = Array.FindIndex(Stage.Chunks, value => value == chunk);
        if (chunkIndex < 0)
            return false;

        CHK_ShowVillagers.Checked = true;
        CHK_AllHeights.Checked = false;
        var clampedY = Math.Clamp((int)y, (int)NUD_Height.Minimum, (int)NUD_Height.Maximum);
        NUD_Height.Value = clampedY;
        CB_Chunk.SelectedIndex = chunkIndex;
        if (CB_Interior.SelectedIndex >= 0)
            CB_Interior.SelectedIndex = -1;
        Chunk = chunk;
        BindInteriors(0);
        if (CB_Interior.Items.Count > 0)
            CB_Interior.SelectedIndex = -1;
        Loading = false;
        LoadParts(false);
        L_Coordinates.Text = $"Villager home — X: {x}  Y: {y}  Z: {z}";
        PB_Map.Invalidate();
        return true;
    }

    public void RefreshLanguage()
    {
        var area = CB_Area.SelectedIndex;
        var pending = (CB_Item.SelectedItem as ItemInfo)?.Value;
        var x = NUD_X.Value;
        var y = NUD_Y.Value;
        var z = NUD_Z.Value;
        var direction = CB_Direction.SelectedIndex;
        var interior = Interior?.Id ?? 0;
        Loading = true;
        TB_Search.Clear();
        BindAreas();
        CB_Area.SelectedIndex = area;
        BindInteriors(interior);
        Loading = false;
        LoadParts(false);
        Loading = true;
        if (pending.HasValue)
            CB_Item.SelectedValue = pending.Value;
        NUD_X.Value = x;
        NUD_Y.Value = y;
        NUD_Z.Value = z;
        CB_Direction.SelectedIndex = direction;
        Loading = false;
        LoadVillagers();
        UpdatePreview();
    }

    private void LoadArea()
    {
        Stage = null;
        SelectedPart = null;
        Loading = true;
        CB_Chunk.Items.Clear();
        CB_Interior.DataSource = null;
        try
        {
            if (SAV != null && SelectedArea >= 0)
            {
                Stage = SAV.GetStage(SAV.StageIds[SelectedArea]);
                foreach (var chunk in Stage.Chunks)
                    CB_Chunk.Items.Add(new ItemInfo((ushort)chunk, $"X {(chunk & 63) * 32} / Z {(chunk >> 6) * 32}"));
                CB_Chunk.DisplayMember = nameof(ItemInfo.Text);
                CB_Chunk.SelectedIndex = 0;
                Chunk = ((ItemInfo)CB_Chunk.SelectedItem!).Value;
                BindInteriors(0);
            }
            L_Count.Text = Stage == null ? "No areas are available." : $"{Stage.Parts.Length:N0} placed objects";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            L_Count.Text = ex.Message;
        }
        finally { Loading = false; }
        CB_Chunk.Enabled = Stage != null;
        TB_Search.Enabled = Stage != null;
        LoadParts(true);
    }

    private void LoadParts(bool center)
    {
        Loading = true;
        var entries = Stage?.Parts.Select(z => new MapEntry(z,
                $"{GetItemName(z.Info.ItemId)} [{z.X}, {z.Y}, {z.Z}] (#{z.Index})"))
            .Where(z => z.Text.Contains(TB_Search.Text, StringComparison.CurrentCultureIgnoreCase))
            .Where(z => !CHK_VisibleOnly.Checked && Interior == null || IsVisible(z.Part))
            .OrderBy(z => GetItemName(z.Part.Info.ItemId)).ThenBy(z => z.Part.Index).ToArray() ?? [];
        var selected = SelectedPart;
        LB_Parts.DataSource = entries;
        LB_Parts.DisplayMember = nameof(MapEntry.Text);
        LB_Parts.SelectedIndex = Array.FindIndex(entries, z => z.Part == selected);
        if (LB_Parts.SelectedIndex < 0 && entries.Length != 0)
        {
            var first = Array.FindIndex(entries, z => Stage?.CanEdit(z.Part) == true);
            LB_Parts.SelectedIndex = first >= 0 ? first : 0;
        }
        SelectedPart = (LB_Parts.SelectedItem as MapEntry)?.Part;
        L_Count.Text = Stage == null ? "No areas are available." : $"{entries.Length:N0} of {Stage.Parts.Length:N0} placed objects";
        Loading = false;
        LoadPart(center);
    }

    private void LoadPart(bool center)
    {
        Loading = true;
        var part = SelectedPart;
        GB_Details.Enabled = part != null;
        if (part == null)
        {
            PB_Item.Image = null;
            L_Item.Text = L_Details.Text = string.Empty;
            CB_Item.DataSource = null;
        }
        else
        {
            var choices = MapPartInfo.All.ToArray().Where(z => z.CanEdit || z.Value == part.Variation)
                .Select(z => new ItemInfo(z.Value, GetItemName(z.ItemId))).OrderBy(z => z.Text).ThenBy(z => z.Value).ToArray();
            CB_Item.DataSource = choices;
            CB_Item.DisplayMember = nameof(ItemInfo.Display);
            CB_Item.ValueMember = nameof(ItemInfo.Value);
            CB_Item.SelectedValue = part.Variation;
            NUD_X.Value = part.X;
            NUD_Y.Value = part.Y;
            NUD_Z.Value = part.Z;
            CB_Direction.SelectedIndex = part.Direction;
            CB_Item.Enabled = NUD_X.Enabled = NUD_Y.Enabled = NUD_Z.Enabled = CB_Direction.Enabled = Stage!.CanEdit(part);
            if (center)
            {
                CB_Chunk.SelectedIndex = Array.FindIndex(Stage!.Chunks, z => z == part.Chunk);
                Chunk = part.Chunk;
                NUD_Height.Value = part.Y;
                BindInteriors(Stage.GetInterior(part)?.Id ?? 0);
            }
        }
        Loading = false;
        UpdatePreview();
    }

    public void SaveChanges()
    {
        if (Loading || Stage == null || SelectedPart == null || !HasChanges || CB_Item.SelectedItem is not ItemInfo item)
            return;
        Stage.SetPart(SelectedPart, item.Value, (int)NUD_X.Value, (int)NUD_Y.Value, (int)NUD_Z.Value, CB_Direction.SelectedIndex);
    }

    private bool TrySaveChanges()
    {
        try { SaveChanges(); return true; }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "Map", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void UpdatePreview()
    {
        B_Undo.Enabled = Stage?.CanUndo == true;
        B_Redo.Enabled = Stage?.CanRedo == true;
        B_Set.Enabled = false;
        if (SelectedPart != null && Stage != null && CB_Item.SelectedItem is ItemInfo choice)
        {
            var info = MapPartInfo.Get(choice.Value);
            var bounds = Stage.CanEdit(SelectedPart)
                ? info.GetBounds((int)NUD_X.Value, (int)NUD_Y.Value, (int)NUD_Z.Value, CB_Direction.SelectedIndex)
                : Stage.GetDisplayBounds(SelectedPart);
            PB_Item.Image = ItemSprite.GetItemSprite(info.ItemId);
            L_Item.Text = GetItemName(info.ItemId);
            L_Details.Text = $"Item {info.ItemId:D4} / Part {info.Value:D4}\r\nSize: {bounds.Width} X, {bounds.Height} Y, {bounds.Depth} Z";
            var error = Stage.GetEditError(SelectedPart, choice.Value, (int)NUD_X.Value, (int)NUD_Y.Value, (int)NUD_Z.Value, CB_Direction.SelectedIndex);
            L_EditStatus.Text = error ?? (HasChanges ? "Press Set to place." : "Right-click a map cell to position this object, then press Set.");
            L_EditStatus.ForeColor = error == null ? SystemColors.ControlText : SystemColors.GrayText;
            B_Set.Enabled = error == null && HasChanges;
        }
        else
            L_EditStatus.Text = string.Empty;
        PB_Map.Invalidate();
    }

    private void CB_Area_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (Loading)
            return;
        if (!TrySaveChanges())
        {
            Loading = true;
            CB_Area.SelectedIndex = SelectedArea;
            Loading = false;
            return;
        }
        SelectedArea = CB_Area.SelectedIndex;
        LoadArea();
    }

    private void LB_Parts_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (Loading)
            return;
        if (!TrySaveChanges())
        {
            Loading = true;
            LB_Parts.SelectedIndex = Array.FindIndex((MapEntry[])LB_Parts.DataSource!, z => z.Part == SelectedPart);
            Loading = false;
            return;
        }
        SelectedPart = (LB_Parts.SelectedItem as MapEntry)?.Part;
        LoadPart(true);
        if (Interior != null || CHK_VisibleOnly.Checked)
            LoadParts(false);
    }

    private void TB_Search_TextChanged(object sender, EventArgs e)
    {
        if (Loading || !TrySaveChanges())
            return;
        LoadParts(true);
        LoadVillagers();
    }

    private void LoadVillagers()
    {
        if (SAV == null)
        {
            LB_Villagers.DataSource = null;
            L_VillagerCount.Text = "0 villagers";
            return;
        }

        var wasLoading = Loading;
        Loading = true;
        var entries = SAV.Common.Villagers
            .Where(v => !v.IsEmpty)
            .Select(v =>
            {
                var name = GetVillagerName(v.Index);
                var home = v.Home;
                var location = home.Type == 0
                    ? "No home assigned"
                    : $"{GetAreaName(home.StageId)} · Home ID {home.UniqueId} · {home.BlockX}, {home.BlockY}, {home.BlockZ}";
                return new VillagerMapEntry(v, $"{name} — {location}");
            })
            .Where(v => GetVillagerName(v.Villager.Index).Contains(TB_Search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(v => GetVillagerName(v.Villager.Index), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(v => v.Villager.Index)
            .ToArray();

        var selected = HighlightedVillagerIndex;
        if (selected >= 0 && !entries.Any(v => v.Villager.Index == selected))
            HighlightedVillagerIndex = selected = -1;
        LB_Villagers.DataSource = entries;
        LB_Villagers.DisplayMember = nameof(VillagerMapEntry.Text);
        LB_Villagers.SelectedIndex = Array.FindIndex(entries, v => v.Villager.Index == selected);
        L_VillagerCount.Text = $"{entries.Length} of {SAV.Common.Villagers.Count(v => !v.IsEmpty)} villagers";
        Loading = wasLoading;
    }

    private void LB_Villagers_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (Loading || LB_Villagers.SelectedItem is not VillagerMapEntry entry)
            return;
        if (!TrySaveChanges())
            return;

        var home = entry.Villager.Home;
        HighlightedVillagerIndex = entry.Villager.Index;
        if (home.Type == 0 || home.BlockX < 0 || home.BlockY < 0 || home.BlockZ < 0)
        {
            L_Coordinates.Text = $"{GetVillagerName(entry.Villager.Index)} — no home assigned.";
            PB_Map.Invalidate();
            return;
        }

        if (!NavigateToHome(home.StageId, home.BlockX, home.BlockY, home.BlockZ))
        {
            L_Coordinates.Text = $"{GetVillagerName(entry.Villager.Index)} — home is not on an available map area.";
            PB_Map.Invalidate();
        }
    }

    private void LB_Villagers_DrawItem(object sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || LB_Villagers.Items[e.Index] is not VillagerMapEntry entry)
            return;
        var size = Math.Min(34, e.Bounds.Height - 4);
        var image = VillagerSprite.GetVillagerSprite(entry.Villager.Index);
        if (image != null)
            e.Graphics.DrawImage(image, new Rectangle(e.Bounds.Left + 3, e.Bounds.Top + 2, size, size));
        var bounds = new Rectangle(e.Bounds.Left + size + 8, e.Bounds.Top + 1, e.Bounds.Width - size - 10, e.Bounds.Height - 2);
        TextRenderer.DrawText(e.Graphics, entry.Text, e.Font ?? LB_Villagers.Font, bounds, e.ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
    }

    private static string GetVillagerName(int index)
    {
        var names = GameInfo.Strings.villagerlist;
        return (uint)index < names.Length && names[index].Length != 0
            ? names[index]
            : $"Pokémon {index:D4}";
    }

    private void TB_Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter || Loading || SAV == null || string.IsNullOrWhiteSpace(TB_Search.Text))
            return;

        e.Handled = true;
        e.SuppressKeyPress = true;
        if (!TrySaveChanges())
            return;

        var term = TB_Search.Text.Trim();
        var matches = SAV.Common.Villagers
            .Where(v => !v.IsEmpty && v.Home.Type != 0 && v.Home.BlockX >= 0 && v.Home.BlockY >= 0 && v.Home.BlockZ >= 0)
            .Where(v => GetVillagerName(v.Index).Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .Select(v => new VillagerMapEntry(v,
                $"{GetVillagerName(v.Index)} — {GetAreaName(v.Home.StageId)} — Home ID {v.Home.UniqueId} — " +
                $"X: {v.Home.BlockX}, Y: {v.Home.BlockY}, Z: {v.Home.BlockZ}"))
            .OrderBy(v => string.Equals(GetVillagerName(v.Villager.Index), term, StringComparison.CurrentCultureIgnoreCase) ? 0 :
                GetVillagerName(v.Villager.Index).StartsWith(term, StringComparison.CurrentCultureIgnoreCase) ? 1 : 2)
            .ThenBy(v => GetVillagerName(v.Villager.Index), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(v => v.Villager.Home.StageId)
            .ThenBy(v => v.Villager.Home.UniqueId)
            .ToArray();

        if (matches.Length == 0)
        {
            MessageBox.Show(this, $"No Pokémon with a home matching ‘{term}’ were found.",
                "Pokémon search", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var selected = matches.Length == 1 ? 0 : SelectVillagerHome(matches);
        if (selected < 0)
            return;

        var villager = matches[selected].Villager;
        HighlightedVillagerIndex = villager.Index;
        var listIndex = Array.FindIndex((VillagerMapEntry[])LB_Villagers.DataSource!, v => v.Villager.Index == villager.Index);
        if (listIndex >= 0)
        {
            var wasLoading = Loading;
            Loading = true;
            LB_Villagers.SelectedIndex = listIndex;
            Loading = wasLoading;
        }

        var home = villager.Home;
        if (!NavigateToHome(home.StageId, home.BlockX, home.BlockY, home.BlockZ))
        {
            MessageBox.Show(this, "The selected Pokémon home is not part of an available map area.",
                "Pokémon search", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private int SelectVillagerHome(VillagerMapEntry[] matches)
    {
        using var dialog = new Form
        {
            Text = "Select Pokémon home",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(620, 300)
        };
        var list = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true
        };
        list.Items.AddRange(matches.Select(v => (object)v.Text).ToArray());
        list.SelectedIndex = 0;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8, 4, 8, 4)
        };
        var go = new Button { Text = "Go to map", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        list.SelectedIndexChanged += (_, _) => go.Enabled = list.SelectedIndex >= 0;
        list.DoubleClick += (_, _) =>
        {
            if (list.SelectedIndex >= 0)
                dialog.DialogResult = DialogResult.OK;
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(go);
        dialog.Controls.Add(list);
        dialog.Controls.Add(buttons);
        dialog.AcceptButton = go;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? list.SelectedIndex : -1;
    }

    private void View_Changed(object sender, EventArgs e)
    {
        if (Loading)
            return;
        if (CB_Chunk.SelectedItem is ItemInfo chunk)
            Chunk = chunk.Value;
        if ((CHK_VisibleOnly.Checked || Interior != null) && TrySaveChanges())
            LoadParts(false);
        PB_Map.Invalidate();
    }

    private void BindInteriors(int selected)
    {
        var loading = Loading;
        Loading = true;
        var rooms = Stage?.Interiors.Where(z => z.Chunk == Chunk).ToArray() ?? [];
        CB_Interior.DataSource = rooms;
        CB_Interior.SelectedIndex = rooms.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(rooms, z => z.Id == selected));
        CB_Interior.Enabled = rooms.Length != 0;
        B_Interiors.Enabled = Stage?.Interiors.Length > 0;
        Loading = loading;
    }

    private void CB_Chunk_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (Loading || CB_Chunk.SelectedItem is not ItemInfo chunk)
            return;
        if (!TrySaveChanges())
        {
            Loading = true;
            CB_Chunk.SelectedIndex = Array.FindIndex(Stage!.Chunks, z => z == Chunk);
            Loading = false;
            return;
        }
        Chunk = chunk.Value;
        BindInteriors(0);
        if (Interior is { } room)
            NUD_Height.Value = room.Floor + 1;
        LoadParts(false);
    }

    private void CB_Interior_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (!Loading && TrySaveChanges())
        {
            if (Interior is { } room)
                NUD_Height.Value = room.Floor + 1;
            LoadParts(false);
        }
    }

    private void B_Interiors_Click(object sender, EventArgs e)
    {
        var room = Stage?.Interiors.FirstOrDefault();
        if (room != null)
            CB_Chunk.SelectedIndex = Array.FindIndex(Stage!.Chunks, z => z == room.Chunk);
    }

    private bool IsVisible(MapPart part)
    {
        if (Stage == null)
            return false;
        var bounds = Stage.GetDisplayBounds(part);
        if (Interior is { } room && (!room.Contains(part) || part.Y <= room.Floor || part.Y >= room.Ceiling || part.Info.ItemId == 0))
            return false;
        return bounds.Intersects(new((Chunk & 63) * 32, 0, (Chunk >> 6) * 32, 32, 128, 32)) &&
            (CHK_AllHeights.Checked || NUD_Height.Value >= bounds.Y && NUD_Height.Value < bounds.Y + bounds.Height);
    }

    private void Placement_Changed(object sender, EventArgs e)
    {
        if (!Loading)
            UpdatePreview();
    }

    private void B_Set_Click(object sender, EventArgs e)
    {
        ValidateChildren();
        if (TrySaveChanges())
            LoadParts(false);
    }

    private void B_Undo_Click(object sender, EventArgs e)
    {
        Stage?.UndoEdit();
        LoadParts(false);
    }

    private void B_Redo_Click(object sender, EventArgs e)
    {
        Stage?.RedoEdit();
        LoadParts(false);
    }

    private void LB_Parts_DrawItem(object sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || LB_Parts.Items[e.Index] is not MapEntry entry)
            return;
        var image = ItemSprite.GetItemSprite(entry.Part.Info.ItemId);
        var size = e.Bounds.Height - 4;
        if (image != null)
            e.Graphics.DrawImage(image, new Rectangle(e.Bounds.Left + 2, e.Bounds.Top + 2, size, size));
        var bounds = new Rectangle(e.Bounds.Left + size + 6, e.Bounds.Top, e.Bounds.Width - size - 6, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, entry.Text, e.Font ?? LB_Parts.Font, bounds, e.ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
    }

    private void CB_Item_DrawItem(object sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || CB_Item.Items[e.Index] is not ItemInfo item)
            return;
        var image = ItemSprite.GetItemSprite(MapPartInfo.Get(item.Value).ItemId);
        var size = e.Bounds.Height - 4;
        if (image != null)
            e.Graphics.DrawImage(image, new Rectangle(e.Bounds.Left + 2, e.Bounds.Top + 2, size, size));
        var bounds = new Rectangle(e.Bounds.Left + size + 6, e.Bounds.Top, e.Bounds.Width - size - 6, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, item.Display, e.Font ?? CB_Item.Font, bounds, e.ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
    }

    private int CellSize => Math.Max(1, Math.Min(PB_Map.Width - 1, PB_Map.Height - 1) / 32);
    private Rectangle MapRectangle => new((PB_Map.Width - CellSize * 32) / 2, (PB_Map.Height - CellSize * 32) / 2, CellSize * 32, CellSize * 32);

    private Rectangle GetRectangle(MapBounds bounds)
    {
        var map = MapRectangle;
        return new Rectangle(map.X + (bounds.X - (Chunk & 63) * 32) * CellSize,
            map.Y + (bounds.Z - (Chunk >> 6) * 32) * CellSize, bounds.Width * CellSize, bounds.Depth * CellSize);
    }

    private void PB_Map_Paint(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(SystemColors.AppWorkspace);
        if (Stage == null)
            return;
        var map = MapRectangle;
        g.SetClip(map);
        g.FillRectangle(Brushes.White, map);
        using var ground = new SolidBrush(Color.FromArgb(225, 229, 222));
        var x0 = (Chunk & 63) * 32;
        var z0 = (Chunk >> 6) * 32;
        var layer = Interior is { } room && CHK_AllHeights.Checked
            ? Math.Clamp((int)NUD_Height.Value, room.Floor + 1, room.Ceiling - 1) : (int)NUD_Height.Value;
        for (int z = 0; z < 32; z++)
        for (int x = 0; x < 32; x++)
        {
            if (Stage.GetCell(x0 + x, layer, z0 + z) != 0)
                g.FillRectangle(ground, map.X + x * CellSize, map.Y + z * CellSize, CellSize, CellSize);
        }
        using var grid = new Pen(Color.FromArgb(210, 210, 210));
        for (int i = 0; i <= 32; i++)
        {
            g.DrawLine(grid, map.X + i * CellSize, map.Top, map.X + i * CellSize, map.Bottom);
            g.DrawLine(grid, map.Left, map.Y + i * CellSize, map.Right, map.Y + i * CellSize);
        }
        foreach (var part in Stage.Parts.OrderBy(z => z.Y).ThenBy(z => z.Index))
        {
            var bounds = Stage.GetDisplayBounds(part);
            if (!IsVisible(part))
                continue;
            var rect = GetRectangle(bounds);
            using var fill = new SolidBrush(Color.FromArgb(110, Stage.CanEdit(part) ? Color.LightSteelBlue : Color.LightGray));
            g.FillRectangle(fill, rect);
            g.DrawRectangle(Pens.Gray, rect);
            var image = ItemSprite.GetItemSprite(part.Info.ItemId);
            if (image != null)
            {
                var size = Math.Min(36, Math.Min(rect.Width, rect.Height));
                g.DrawImage(image, new Rectangle(rect.X + (rect.Width - size) / 2, rect.Y + (rect.Height - size) / 2, size, size));
            }
        }
        if (CHK_ShowVillagers.Checked && SAV != null && SelectedArea >= 0 && SelectedArea < SAV.StageIds.Length)
        {
            var villagers = SAV.Common.Villagers.Where(v => !v.IsEmpty && v.Home.Type != 0 &&
                v.Home.StageId == SAV.StageIds[SelectedArea] && v.Home.BlockX >= x0 && v.Home.BlockX < x0 + 32 &&
                v.Home.BlockZ >= z0 && v.Home.BlockZ < z0 + 32 &&
                (CHK_AllHeights.Checked || v.Home.BlockY == layer))
                .GroupBy(v => (v.Home.BlockX, v.Home.BlockY, v.Home.BlockZ));
            foreach (var group in villagers)
            {
                var residents = group.OrderBy(v => v.Index).ToArray();
                var anchorX = map.X + (group.Key.BlockX - x0) * CellSize + CellSize / 2;
                var anchorY = map.Y + (group.Key.BlockZ - z0) * CellSize + CellSize / 2;
                const int spriteSize = 28;
                const int step = 28;
                var columns = Math.Min(3, residents.Length);
                var rows = (int)Math.Ceiling(residents.Length / 3d);
                var originX = anchorX - (columns * step) / 2;
                var originY = anchorY - (rows * step) / 2;
                using var back = new SolidBrush(Color.FromArgb(225, Color.White));
                using var border = new Pen(Color.DarkGreen, 2);
                var groupRect = new Rectangle(originX - 3, originY - 3, columns * step + 6, rows * step + 6);
                g.FillRectangle(back, groupRect);
                g.DrawRectangle(border, groupRect);
                for (int i = 0; i < residents.Length; i++)
                {
                    var sprite = VillagerSprite.GetVillagerSprite(residents[i].Index);
                    if (sprite == null)
                        continue;
                    var col = i % 3;
                    var row = i / 3;
                    var marker = new Rectangle(originX + col * step, originY + row * step, spriteSize, spriteSize);
                    g.DrawImage(sprite, marker);
                    if (residents[i].Index == HighlightedVillagerIndex)
                    {
                        using var highlight = new Pen(Color.Gold, 3);
                        g.DrawRectangle(highlight, Rectangle.Inflate(marker, 2, 2));
                    }
                }
                if (residents.Length > 1)
                {
                    var badge = new Rectangle(groupRect.Right - 15, groupRect.Top - 7, 22, 18);
                    using var badgeFill = new SolidBrush(Color.DarkGreen);
                    g.FillEllipse(badgeFill, badge);
                    TextRenderer.DrawText(g, residents.Length.ToString(), Font, badge, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
        }
        if (SelectedPart != null && IsVisible(SelectedPart))
        {
            using var selected = new Pen(Color.RoyalBlue, 3);
            g.DrawRectangle(selected, GetRectangle(Stage.GetDisplayBounds(SelectedPart)));
            if (HasChanges && CB_Item.SelectedItem is ItemInfo choice && CB_Direction.SelectedIndex >= 0)
            {
                var bounds = MapPartInfo.Get(choice.Value).GetBounds((int)NUD_X.Value, (int)NUD_Y.Value, (int)NUD_Z.Value, CB_Direction.SelectedIndex);
                using var preview = new Pen(B_Set.Enabled ? Color.ForestGreen : Color.Firebrick, 3) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                g.DrawRectangle(preview, GetRectangle(bounds));
            }
        }
        g.ResetClip();
        g.DrawRectangle(Pens.Black, map);
    }

    private bool GetMapPosition(Point location, out int x, out int z)
    {
        var map = MapRectangle;
        x = (location.X - map.X) / CellSize + (Chunk & 63) * 32;
        z = (location.Y - map.Y) / CellSize + (Chunk >> 6) * 32;
        return Stage != null && map.Contains(location);
    }

    private void PB_Map_MouseMove(object sender, MouseEventArgs e)
    {
        if (!GetMapPosition(e.Location, out var x, out var z))
            return;
        var layer = (int)NUD_Height.Value;
        var groups = CHK_ShowVillagers.Checked && SAV != null && SelectedArea >= 0 && SelectedArea < SAV.StageIds.Length
            ? SAV.Common.Villagers.Where(v => !v.IsEmpty && v.Home.Type != 0 && v.Home.StageId == SAV.StageIds[SelectedArea] &&
                v.Home.BlockX >= (Chunk & 63) * 32 && v.Home.BlockX < (Chunk & 63) * 32 + 32 &&
                v.Home.BlockZ >= (Chunk >> 6) * 32 && v.Home.BlockZ < (Chunk >> 6) * 32 + 32 &&
                (CHK_AllHeights.Checked || v.Home.BlockY == layer))
                .GroupBy(v => (v.Home.BlockX, v.Home.BlockY, v.Home.BlockZ)).ToArray()
            : [];
        var map = MapRectangle;
        var x0 = (Chunk & 63) * 32;
        var z0 = (Chunk >> 6) * 32;
        var hovered = groups.FirstOrDefault(group =>
        {
            var residents = group.Count();
            const int step = 28;
            var columns = Math.Min(3, residents);
            var rows = (int)Math.Ceiling(residents / 3d);
            var anchorX = map.X + (group.Key.BlockX - x0) * CellSize + CellSize / 2;
            var anchorY = map.Y + (group.Key.BlockZ - z0) * CellSize + CellSize / 2;
            var originX = anchorX - (columns * step) / 2;
            var originY = anchorY - (rows * step) / 2;
            var rect = new Rectangle(originX - 3, originY - 3, columns * step + 6, rows * step + 6);
            return rect.Contains(e.Location);
        });
        var villagers = hovered?.OrderBy(v => v.Index).ToArray() ?? groups
            .FirstOrDefault(group => group.Key.BlockX == x && group.Key.BlockZ == z)?.OrderBy(v => v.Index).ToArray() ?? [];
        if (villagers.Length != 0)
        {
            var names = GameInfo.Strings.villagerlist;
            var details = villagers.Select(v => $"{((uint)v.Index < names.Length && names[v.Index].Length != 0 ? names[v.Index] : $"Villager {v.Index:D4}")} (Y {v.Home.BlockY}, Home ID {v.Home.UniqueId})");
            L_Coordinates.Text = string.Join("  |  ", details) + $"     X: {villagers[0].Home.BlockX}  Z: {villagers[0].Home.BlockZ}";
        }
        else
        {
            L_Coordinates.Text = $"X: {x}  Y: {NUD_Height.Value}  Z: {z}     Click to select; right-click to position. Blue: selected. Green/red: pending footprint.";
        }
    }

    private void PB_Map_MouseDown(object sender, MouseEventArgs e)
    {
        if (!GetMapPosition(e.Location, out var x, out var z) || Stage == null)
            return;
        if (e.Button == MouseButtons.Right && SelectedPart != null && Stage.CanEdit(SelectedPart))
        {
            Loading = true;
            NUD_X.Value = x;
            NUD_Z.Value = z;
            Loading = false;
            UpdatePreview();
            return;
        }
        if (e.Button != MouseButtons.Left || !TrySaveChanges())
            return;
        var part = Stage.Parts.Where(p => IsVisible(p) && Stage.GetDisplayBounds(p).Contains(x, CHK_AllHeights.Checked ? p.Y : (int)NUD_Height.Value, z))
            .OrderByDescending(p => p.Y).ThenByDescending(p => p.Index).FirstOrDefault();
        if (part == null)
            return;
        Loading = true;
        TB_Search.Clear();
        SelectedPart = part;
        Loading = false;
        LoadParts(false);
    }
}
