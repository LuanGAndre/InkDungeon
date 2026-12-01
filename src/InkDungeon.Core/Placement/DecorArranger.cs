namespace InkDungeon.Core;

/// <summary>
/// Desenha os móveis (itens <see cref="Tile.Decor"/>): escolhe a variação da arte, encosta na parede
/// ou no canto quem precisa e monta a pegada em cores chapadas. Cada móvel é uma peça só, mesmo os
/// compostos (a estátua com o pedestal, a mesa com a comida), e se apaga sozinho.
/// </summary>
internal static class DecorArranger
{
    /// <summary>Quanto além do tamanho se procura a parede das costas.</summary>
    private const double WallReach = 0.45;

    /// <summary>Quanto uma peça de parede pode andar para encostar de novo (parede mais fina ou grossa).</summary>
    private const double MaxSnap = 0.4;

    /// <summary>Quanto o giro pode ser acertado pela parede.</summary>
    private const double MaxTurn = 15;

    /// <summary>Até onde um móvel que ficou na rocha é puxado de volta.</summary>
    private const double RescueReach = 0.6;

    /// <summary>Até onde se procura o canto de uma teia.</summary>
    private const double CornerReach = 1.8;

    public static void Arrange(PlacementContext context)
    {
        var arranged = context.Unclaimed(Tile.Decor).Select(item => Piece(context, item)).ToList();
        if (arranged.Count == 0) return;
        // O que foi ajustado à mão fica onde a pessoa pôs, mesmo por cima de outra coisa.
        var byHand = arranged.Where(p => p.Sources[0].ByHand == true).ToList();
        // Quem ficou debaixo de algo novo (ou da parede que mudou) sai da frente.
        foreach (var piece in new DecorGiveWay(context).Apply(arranged.Except(byHand).ToList()).Concat(byHand))
        {
            context.Add(piece);
            if (piece.Solid && !piece.Buried)
                context.Block(new OrientedBox(piece.Center, piece.Width, piece.Height, piece.AngleDeg));
        }
    }

    /// <summary>A peça de um móvel, sem mudar nada no desenho.</summary>
    private static DecorPiece Piece(PlacementContext context, SketchItem item)
    {
        var at = new Vec2(item.X, item.Y);
        var role = DecorCatalog.Find(item.Prop);
        if (role is null)
        {
            var turn = item.Angle ?? 0;
            return new DecorPiece(item.Prop ?? "", at, 0.8, 0.8, turn, PieceLayer.Object, "Móvel", [item])
            {
                Flat = [new FlatPart(FlatRole.Decor, FlatShapes.Rect(at, 0.8, 0.8, turn))],
                Anchor = at, FrameAngle = turn, Buried = !context.Map.IsFloor(at),
            };
        }

        var variants = Variants(role, context.Options.Seed, item);
        var (width, height) = Footprint(role, variants);
        (width, height) = (width * item.Scaled, height * item.Scaled);
        var angle = item.Angle ?? DefaultAngle(context, role, at);

        // Quem ficou um pouco na rocha volta para o chão; quem está fundo demais não é pintado.
        var buried = false;
        var byHand = item.ByHand == true;
        if (!byHand && !context.Map.IsFloor(at))
        {
            if (context.Map.MoveOntoFloor(at, 0.05, RescueReach) is { } back) at = back;
            else buried = true;
        }

        if (role.Anchor == DecorAnchor.CornerWeb)
            return Web(context, item, role, variants, at, angle, buried);

        if (byHand)
        {
            // nada: o lugar e o giro são os da pessoa
        }
        else if (!buried && role.Anchor is DecorAnchor.Wall or DecorAnchor.WallMount)
            SnapToWall(context, role, height, ref at, ref angle);
        else if (!buried && role.Solid && !context.Map.RectOnFloor(at, width * 0.7, height * 0.7, angle) &&
                 context.Map.MoveOntoFloor(at, Math.Min(width, height) * 0.4, RescueReach * 0.75) is { } inside)
            at = inside;

        return new DecorPiece(role.Id, at, width, height, angle, role.Layer, role.Name, [item])
        {
            Definition = role, Chosen = variants, Anchor = at, FrameAngle = angle, Buried = buried,
            Flat = DecorShapes.Build(role, at, width, height, angle),
        };
    }

    /// <summary>
    /// Qual variação de cada camada. As peças do mesmo grupo (o mesmo número de arraste: um par de
    /// estátuas, braseiros espelhados) saem iguais; as soltas variam pelo lugar. O que aparece só às
    /// vezes (a comida na mesa) decide pelo lugar.
    /// </summary>
    internal static int[] Variants(DecorRole role, int seed, SketchItem item)
    {
        var place = new Vec2(item.X, item.Y);
        var group = item.Stroke is { } stroke ? new Vec2(stroke, -1000) : place;
        var chosen = new int[role.Parts.Count];
        for (var i = 0; i < chosen.Length; i++)
        {
            var part = role.Parts[i];
            var salt = $"móvel|{role.Id}|{i}";
            var key = part.Chance < 1 ? place : group;
            if (part.Chance < 1 &&
                (PlacementContext.StableHash(seed, place, salt + "|há") >> 11) * (1.0 / (1UL << 53)) >= part.Chance)
            {
                chosen[i] = -1;
                continue;
            }
            chosen[i] = (int)(PlacementContext.StableHash(seed, key, salt) % (ulong)part.Art.Count);
        }
        // A imagem escolhida à mão vale na camada principal.
        if (item.Variant is { } pick && chosen.Length > 0 && chosen[0] >= 0)
            chosen[0] = ((pick % role.Parts[0].Art.Count) + role.Parts[0].Art.Count) % role.Parts[0].Art.Count;
        return chosen;
    }

    /// <summary>O retângulo em volta das camadas escolhidas, centrado na peça, no referencial dela.</summary>
    internal static (double Width, double Height) Footprint(DecorRole role, IReadOnlyList<int> variants)
    {
        double halfW = 0, halfH = 0;
        for (var i = 0; i < role.Parts.Count; i++)
        {
            if (variants[i] < 0) continue;
            var part = role.Parts[i];
            var (w, h) = DecorCatalog.PartExtent(part, part.Art[variants[i]]);
            halfW = Math.Max(halfW, Math.Abs(part.Dx) + w / 2);
            halfH = Math.Max(halfH, Math.Abs(part.Dy) + h / 2);
        }
        return halfW > 0 ? (2 * halfW, 2 * halfH) : (0.8, 0.8);
    }

    /// <summary>Sem giro gravado: as costas para a parede mais próxima, ou o eixo da sala.</summary>
    private static double DefaultAngle(PlacementContext context, DecorRole role, Vec2 at) =>
        role.Anchor switch
        {
            DecorAnchor.Wall or DecorAnchor.WallMount when context.Map.NearestWall(at, 2.5) is { } wall =>
                BackAngle(wall.Inward),
            DecorAnchor.CornerWeb when context.Map.NearestWall(at, 2) is { } near => (-near.Inward).AngleDeg + 45,
            _ => context.RoomAxis(at),
        };

    /// <summary>O giro que deixa as costas (-Y) viradas para a parede de normal dada.</summary>
    internal static double BackAngle(Vec2 inward) => Normalize((-inward).AngleDeg + 90);

    internal static double Normalize(double degrees)
    {
        var angle = Math.IEEERemainder(degrees, 360);
        return angle <= -180 + 1e-9 ? angle + 360 : angle;
    }

    /// <summary>
    /// Leva as costas de uma peça de parede à face de dentro da parede de verdade, que muda com o
    /// estilo (e com o que o usuário redesenhar). Anda pouco; se a parede sumiu, fica onde está.
    /// </summary>
    private static void SnapToWall(PlacementContext context, DecorRole role, double depth, ref Vec2 at, ref double angle)
    {
        var map = context.Map;
        var back = Vec2.FromAngle(angle - 90);
        var reach = depth / 2 + context.WallHalf + WallReach;
        var hit = map.Raycast(at, back, reach);
        if (hit is not { } found || found.Inward.Dot(-back) < 0.7)
        {
            if (map.NearestWall(at, reach) is not { } near || near.Inward.Dot(-back) < 0.85) return;
            hit = near;
        }

        var normal = hit.Value.Inward;
        var distance = (at - hit.Value.Point).Dot(normal);
        var wanted = context.WallHalf - role.Overlap + depth / 2;
        var step = wanted - distance;
        if (Math.Abs(step) > MaxSnap) return;
        var moved = at + normal * step;
        if (!map.IsFloor(moved)) return;
        at = moved;

        var aligned = BackAngle(normal);
        if (Math.Abs(Math.IEEERemainder(aligned - angle, 360)) <= MaxTurn) angle = aligned;
    }

    /// <summary>
    /// Uma teia vai com o canto da imagem no canto de verdade da sala (um pouco para dentro da
    /// parede). O giro do objeto diz para onde o canto aponta.
    /// </summary>
    private static DecorPiece Web(
        PlacementContext context, SketchItem item, DecorRole role, int[] variants, Vec2 at, double outward,
        bool buried)
    {
        var part = role.Parts[0];
        var art = part.Art[Math.Max(0, variants[0])];
        var bisector = Vec2.FromAngle(outward);
        var corner = FindCorner(context.Map, at, bisector);
        if (corner is { } found) bisector = found.Outward;
        var direction = bisector.AngleDeg;
        var turn = direction + art.Turn;

        // O canto da imagem que vai para o vértice (no referencial da própria imagem).
        var local = Vec2.FromAngle(-art.Turn);
        var canvas = art.Canvas;
        var cornerInImage = new Vec2(Math.Sign(local.X) * canvas.W / 2, Math.Sign(local.Y) * canvas.H / 2) * part.Scale;

        Vec2 imageCenter, middle;
        if (corner is { } vertex)
        {
            var tip = vertex.Point - bisector * (0.9 * context.WallHalf);
            imageCenter = tip - cornerInImage.Rotate(turn);
            middle = imageCenter + (new Vec2(art.OffsetX, art.OffsetY) * part.Scale).Rotate(turn);
        }
        else middle = at;

        double width = art.Width * part.Scale, height = art.Height * part.Scale;
        return new DecorPiece(role.Id, middle, width, height, Normalize(turn), role.Layer, role.Name, [item])
        {
            Definition = role, Chosen = variants, Anchor = middle, FrameAngle = Normalize(direction), Buried = buried,
            Flat = DecorShapes.Web(art, middle, width, height, turn),
        };
    }

    /// <summary>
    /// O canto de sala (de 55 a 125 graus, paredes de pelo menos 0,5) mais perto do ponto cuja
    /// bissetriz para fora aponta mais ou menos para onde o objeto diz.
    /// </summary>
    internal static (Vec2 Point, Vec2 Outward)? FindCorner(FloorMap map, Vec2 at, Vec2 outward)
    {
        (Vec2 Point, Vec2 Outward)? best = null;
        var bestDistance = double.MaxValue;
        var near = map.WallsNear(at, CornerReach);
        foreach (var i in near)
        {
            var first = map.Walls[i];
            foreach (var j in near)
            {
                var second = map.Walls[j];
                if (i == j || second.Loop != first.Loop || Vec2.DistanceSquared(first.B, second.A) > 1e-8) continue;
                if (first.Length < 0.5 || second.Length < 0.5) continue;
                // O chão fica à direita de quem anda: num canto de sala o contorno vira para a direita.
                var turn = Math.Atan2(first.Direction.Cross(second.Direction), first.Direction.Dot(second.Direction)) *
                           (180 / Math.PI);
                if (turn is < 55 or > 125) continue;
                var away = -(first.Inward + second.Inward).Unit;
                if (away.Dot(outward) < 0.75) continue;
                var distance = Vec2.Distance(first.B, at);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = (first.B, away);
            }
        }
        return best;
    }
}
