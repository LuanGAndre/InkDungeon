namespace InkDungeon.Core.Generation;

/// <summary>
/// Gerador de mapas aleatórios que devolve um <see cref="FreeSketch"/>. A mesma semente com as
/// mesmas opções sempre gera o mesmo mapa.
/// </summary>
public static class SketchGenerator
{
    private const int Attempts = 6;

    public static GeneratedMap Generate(int seed, SketchGeneratorOptions? options = null)
    {
        var o = options ?? new SketchGeneratorOptions();
        if (o.Width is < FreeSketch.MinSide or > FreeSketch.MaxSide || o.Height is < FreeSketch.MinSide or > FreeSketch.MaxSide)
            throw new ArgumentException($"Largura e altura precisam ficar entre {FreeSketch.MinSide} e {FreeSketch.MaxSide}.");

        var style = Resolve(o);
        // A vila é ao ar livre e não passa pelo arremate das masmorras.
        if (style == LayoutStyle.Village) return VillageLayout.Build(o, seed);
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            // Depois de várias falhas, cai na masmorra clássica, que sempre fecha.
            var current = attempt < Attempts - 2 ? style : LayoutStyle.Dungeon;
            var layout = BuildLayout(o, current, seed, attempt);
            if (layout is null) continue;
            if (TryFinish(o, layout, seed, attempt) is { } map)
            {
                if (current != o.Style) map.Notes.Add($"Formato usado: {current}.");
                return map;
            }
        }
        return TryFinish(o, SingleHall(o), seed, Attempts)
            ?? throw new InvalidOperationException("Não foi possível gerar o mapa.");
    }

    /// <summary>Formatos que não cabem no tamanho pedido trocam para um parecido.</summary>
    private static LayoutStyle Resolve(SketchGeneratorOptions o)
    {
        int small = Math.Min(o.Width, o.Height), large = Math.Max(o.Width, o.Height);
        return o.Style switch
        {
            LayoutStyle.Auto => LayoutStyle.Dungeon,
            LayoutStyle.Temple when small < 14 || large < 18 => LayoutStyle.Dungeon,
            LayoutStyle.Fortress when small < 30 => LayoutStyle.Building,
            LayoutStyle.Crypt when small < 14 => LayoutStyle.Dungeon,
            LayoutStyle.Village when small < VillageLayout.MinSide => LayoutStyle.Building,
            _ => o.Style,
        };
    }

    private static Layout? BuildLayout(SketchGeneratorOptions o, LayoutStyle style, int seed, int attempt)
    {
        // Cada etapa tem a própria sequência: mudar armadilhas ou mobília não muda o desenho.
        var rng = GenRng.Stream(seed, "formato-" + style, attempt);
        return style switch
        {
            LayoutStyle.Cave => CaveLayout.Build(o, rng),
            LayoutStyle.Crypt => CryptLayout.Build(o, rng),
            LayoutStyle.Temple => TempleLayout.Build(o, rng),
            LayoutStyle.Fortress => FortressLayout.Build(o, rng),
            LayoutStyle.Building => BuildingLayout.Build(o, rng),
            LayoutStyle.Ruins => RuinsLayout.Build(o, rng),
            _ => DungeonLayout.Build(o, rng),
        };
    }

    private static Layout SingleHall(SketchGeneratorOptions o)
    {
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Dungeon };
        var r = new CellRect(2, 2, o.Width - 2, o.Height - 2);
        var room = layout.AddRoom(RoomRole.Great, r);
        room.Parts.Add(GenGeometry.Chamfered(r, 2));
        return layout;
    }

    /// <summary>As formas do desenho: corredores, salas e, por último, a rocha que sobra no meio.</summary>
    internal static List<SketchShape> Shapes(Layout layout)
    {
        if (layout.CustomShapes is { } custom) return custom;
        var shapes = new List<SketchShape>();
        // Pátios e cruzamentos são áreas; corredores são riscos com largura (Exact: não ganham porta
        // sozinhos nem passam pela limpeza de contorno).
        foreach (var room in layout.Rooms.Where(r => r.Outdoor || r.IsJunction))
            shapes.AddRange(room.Parts.Select(p => GenGeometry.ToShape(ShapeKind.CorridorArea, p)));
        foreach (var corridor in layout.Corridors)
            shapes.AddRange(GenGeometry.CorridorShapes(corridor));
        foreach (var room in layout.Rooms.Where(r => !r.Outdoor && !r.IsJunction))
            shapes.AddRange(room.Parts.Select(p => GenGeometry.ToShape(ShapeKind.Room, p)));
        shapes.AddRange(layout.Rocks.Select(p => GenGeometry.ToShape(ShapeKind.Rock, p)));
        return shapes;
    }

    private static GeneratedMap? TryFinish(SketchGeneratorOptions o, Layout layout, int seed, int attempt)
    {
        var sketch = new FreeSketch(o.Width, o.Height);
        foreach (var shape in Shapes(layout)) sketch.Add(shape);
        SketchGeometry geometry;
        try
        {
            geometry = sketch.Geometry;
        }
        catch (InvalidOperationException)
        {
            return null; // o Skia não conseguiu unir as formas: tenta outro mapa
        }
        var grid = SubGrid.FromPath(geometry.Floor, o.Width, o.Height);
        var plan = new Floorplan(layout, grid);

        // Todo o chão precisa ser uma coisa só, com passagens de pelo menos 0,75 quadrado.
        if (!OneFloor(plan)) return null;

        var dressing = new Dressing(o, layout, plan, sketch.Map, seed, attempt);
        if (!dressing.Run()) return null;

        foreach (var item in dressing.Items)
            if (!sketch.Place(item)) return null;
        // Os móveis vêm por último e têm sorteio próprio: ligar ou desligar não muda o resto do mapa.
        if (o.Furnish)
            Furnisher.Furnish(
                sketch, seed, GenFurnishing.Hints(layout, dressing.EntranceRoom, dressing.ExitRoom), o.Furnishing);

        return new GeneratedMap
        {
            Sketch = sketch, Layout = layout, Attempt = attempt,
            GuardedRooms = dressing.Guarded, EntranceRoom = dressing.EntranceRoom, ExitRoom = dressing.ExitRoom,
            PlannedItems = dressing.Items,
        };
    }

    /// <summary>Todas as salas têm chão e se alcançam; o chão inteiro é um pedaço só.</summary>
    private static bool OneFloor(Floorplan plan)
    {
        var rooms = Enumerable.Range(0, plan.Layout.Rooms.Count)
            .Where(id => !plan.Layout.Rooms[id].IsJunction && plan.Cells[id].Count > 0).ToList();
        if (rooms.Count == 0 ||
            plan.Layout.Rooms.Any(r => !r.IsJunction && !r.Outdoor && plan.Cells[r.Id].Count < 2)) return false;
        var reach = plan.RoomDistances(plan.Anchor(rooms[0]), null, true);
        if (rooms.Any(id => reach[id] == int.MaxValue)) return false;

        var all = new SubGrid(plan.W, plan.H);
        plan.Grid.Set.CopyTo(all.Set, 0);
        return all.Components(true).Count(c => c.Count > 4) == 1;
    }
}
