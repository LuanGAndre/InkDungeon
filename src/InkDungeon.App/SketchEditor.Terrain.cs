using System.ComponentModel;
using InkDungeon.Core;
using Point = System.Drawing.Point;

namespace InkDungeon.App;

// O menu do botão direito: mobiliar, limpar e o terreno da sala ou do corredor clicado.
internal sealed partial class SketchEditor
{
    internal const string MapTerrain = "O do mapa";
    internal const string FloorOnlyText = "Trocar só o piso";
    internal const string FurnishRoomText = "Mobiliar esta sala";
    internal const string ClearRoomText = "Limpar esta sala";
    internal const string ClearHallText = "Limpar este corredor";
    internal const string DivideRoomText = "Dividir em seções";
    internal const string RemoveSectionsText = "Tirar as paredes internas";

    /// <summary>O ambiente escolhido na página Gerador, para mobiliar uma sala.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<FurnishingModel?>? ChosenFurnishing { get; set; }

    private ContextMenuStrip? _terrainMenu;

    /// <summary>Para conferir o menu sem abri-lo na tela.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<ContextMenuStrip, Point>? OpenMenu { get; set; }

    private void ShowTerrainMenu(Vec2 at, Point where)
    {
        var room = _sketch.IsRoom(at.X, at.Y);
        var current = _sketch.TerrainAt(at.X, at.Y);

        _terrainMenu?.Dispose();
        _terrainMenu = new ContextMenuStrip
        {
            Renderer = Theme.Renderer, BackColor = Theme.Chrome, ForeColor = Theme.ChromeText,
            ShowImageMargin = false, ShowCheckMargin = true,
        };
        var furnished = _sketch.DecorIn(at.X, at.Y).Count > 0;
        // Corredor não ganha móveis; sala já mobiliada precisa ser limpa antes.
        if (room) Action(FurnishRoomText, !furnished, () => FurnishRoomAt(at));
        Action(room ? ClearRoomText : ClearHallText, furnished, () => ClearAt(at));
        if (room)
        {
            Sections();
            if (_sketch.HasSections(at.X, at.Y)) Action(RemoveSectionsText, true, () => RemoveSectionsAt(at));
        }
        _terrainMenu.Items.Add(new ToolStripSeparator());
        _terrainMenu.Items.Add(new ToolStripLabel(room ? "Terreno desta sala" : "Terreno deste corredor")
        {
            Tag = Theme.Notice,
        });
        _terrainMenu.Items.Add(new ToolStripSeparator());
        foreach (var preset in MapCatalog.Presets) Option(preset.Name, preset.Name);
        var floors = Menus.Sub(_terrainMenu.Items, FloorOnlyText);
        foreach (var floor in MapCatalog.Floors)
        {
            var name = MapCatalog.FloorPrefix + floor.Name;
            Menus.Add(floors.DropDownItems, floor.Name, () => ApplyTerrain(at, name)).Checked = current == name;
        }
        _terrainMenu.Items.Add(new ToolStripSeparator());
        Option(MapTerrain, null);

        if (OpenMenu is { } open) open(_terrainMenu, where);
        else _terrainMenu.Show(this, where);

        // Como no Mobiliar, a sala precisa estar sem móveis: uma parede passaria por cima deles.
        void Sections()
        {
            var most = furnished ? 1 : _sketch.MaxSections(at.X, at.Y);
            var menu = new ToolStripMenuItem(DivideRoomText) { Enabled = most > 1 };
            var drop = (ToolStripDropDownMenu)menu.DropDown;
            drop.Renderer = Theme.Renderer;
            drop.BackColor = Theme.Chrome;
            drop.ForeColor = Theme.ChromeText;
            drop.ShowImageMargin = false;
            for (var count = 2; count <= most; count++)
            {
                var sections = count;
                var item = new ToolStripMenuItem($"{sections} seções") { ForeColor = Theme.ChromeText };
                item.Click += (_, _) => DivideAt(at, sections);
                menu.DropDownItems.Add(item);
            }
            _terrainMenu!.Items.Add(menu);
        }

        void Action(string text, bool enabled, System.Action run)
        {
            var item = new ToolStripMenuItem(text) { Enabled = enabled };
            item.Click += (_, _) => run();
            _terrainMenu!.Items.Add(item);
        }

        void Option(string text, string? terrain)
        {
            var item = new ToolStripMenuItem(text) { Checked = current == terrain };
            item.Click += (_, _) => ApplyTerrain(at, terrain);
            _terrainMenu!.Items.Add(item);
        }
    }

    private void FurnishRoomAt(Vec2 at)
    {
        var furnished = _sketch.Clone();
        var added = Furnisher.FurnishRoom(
            furnished, Random.Shared.Next(), at.X, at.Y, ChosenFurnishing?.Invoke()); // sorteio novo a cada vez
        if (added == 0)
        {
            Notice?.Invoke(this, "Não coube nenhum móvel nesta sala.");
            return;
        }
        Replace(furnished);
        Notice?.Invoke(this, $"Móveis colocados nesta sala: {added}. Ctrl+Z desfaz.");
    }

    // Só móveis e plantas: portas, escadas, baús e armadilhas ficam.
    private void ClearAt(Vec2 at)
    {
        var decor = _sketch.DecorIn(at.X, at.Y);
        var before = _sketch.Clone();
        if (!_sketch.Remove(decor.ToList())) return;

        Remember(new Step(before, null));
        Changed();
        Notice?.Invoke(this, $"Móveis e plantas tirados: {decor.Count}. Ctrl+Z desfaz.");
    }

    private void DivideAt(Vec2 at, int sections)
    {
        var before = _sketch.Clone();
        if (!_sketch.Divide(at.X, at.Y, sections, Random.Shared.Next())) // arranjo novo a cada vez
        {
            Notice?.Invoke(this, "Não deu para dividir esta sala.");
            return;
        }

        Remember(new Step(before, null));
        Changed();
        Notice?.Invoke(this, $"Sala dividida em {sections} seções. Ctrl+Z desfaz.");
    }

    private void RemoveSectionsAt(Vec2 at)
    {
        var before = _sketch.Clone();
        if (!_sketch.ClearSections(at.X, at.Y)) return;

        Remember(new Step(before, null));
        Changed();
        Notice?.Invoke(this, "Paredes internas tiradas. Ctrl+Z desfaz.");
    }

    // A área inteira muda, e o desfazer volta.
    private void ApplyTerrain(Vec2 at, string? terrain)
    {
        var before = _sketch.Clone();
        if (!_sketch.SetTerrain(at.X, at.Y, terrain)) return;

        Remember(new Step(before, null));
        Changed();
        var place = _sketch.IsRoom(at.X, at.Y) ? "Sala" : "Corredor";
        Notice?.Invoke(this, $"{place}: {terrain ?? "terreno do mapa"}. Ctrl+Z desfaz.");
    }
}