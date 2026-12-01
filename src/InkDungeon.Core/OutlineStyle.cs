namespace InkDungeon.Core;

/// <summary>Como a imagem do mapa trata o contorno desenhado. O desenho em si não muda.</summary>
public enum OutlineStyle
{
    AsDrawn,

    /// <summary>Paredes retas e na grade, para casas e tavernas.</summary>
    Tidy,

    /// <summary>Paredes irregulares, para cavernas.</summary>
    Natural,
}

public sealed partial class FreeSketch
{
    private const double ItemReach = 1.5; // quanto um objeto acompanha a parede que andou

    private OutlineStyle _outline;

    /// <summary>Uma cópia com o contorno tratado; o próprio desenho em <see cref="OutlineStyle.AsDrawn"/>.</summary>
    public FreeSketch Styled(OutlineStyle style)
    {
        if (style == OutlineStyle.AsDrawn) return this;
        var copy = Clone();
        copy._outline = style;

        // Um objeto que estava no chão não pode sumir na rocha porque a parede andou.
        for (var i = 0; i < copy._items.Count; i++)
        {
            var item = copy._items[i];
            if (!IsFloor(item.X, item.Y) || copy.IsFloor(item.X, item.Y)) continue;
            if (copy.Map.MoveOntoFloor(new Vec2(item.X, item.Y), 0.2, ItemReach) is { } spot)
                copy._items[i] = item with { X = spot.X, Y = spot.Y };
        }
        for (var i = 0; i < copy._terrains.Count; i++)
        {
            var mark = copy._terrains[i];
            if (!IsFloor(mark.X, mark.Y) || copy.IsFloor(mark.X, mark.Y)) continue;
            if (copy.Map.MoveOntoFloor(new Vec2(mark.X, mark.Y), 0.2, ItemReach) is { } spot)
                copy._terrains[i] = mark with { X = spot.X, Y = spot.Y };
        }
        return copy;
    }
}