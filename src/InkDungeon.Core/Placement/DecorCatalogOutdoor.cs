namespace InkDungeon.Core;

/// <summary>Um móvel que tem pincel próprio, para pôr à mão.</summary>
public sealed record PropBrush(string Id, string Name);

/// <summary>Plantas e peças de cidade. As medidas são a caixa do que se vê em cada imagem.</summary>
internal static partial class DecorCatalog
{
    private const string Flora = "3|Woodlands/!Wilderness/Flora/";
    private const string Potted = "1|Decor/Pottery/Potted_Plants/";
    private const string Flags = "1|Decor/Wall_Hangings/Flags_and_Banners/";

    private static DecorRole Plant(
        string id, string name, DecorShape shape, DecorPart part, bool solid = false,
        PieceLayer layer = PieceLayer.Object) => new()
    {
        Id = id, Name = name, Shape = shape, Parts = [part], Solid = solid, Layer = layer, Green = true,
    };

    private static IEnumerable<DecorRole> Outdoor()
    {
        // ---------- Plantas ----------
        yield return Plant("plant-pot", "Vaso de planta", DecorShape.Round, Standing(
            A(Potted + "Potted_Plant_Green_A1_1x1.webp", 0.785, 0.705, 0.028, -0.028),
            A(Potted + "Potted_Plant_Green_B1_1x1.webp", 0.68, 0.77, -0.005, -0.01),
            A(Potted + "Potted_Plant_Multicolor1_A1_1x1.webp", 0.785, 0.705, 0.028, -0.028),
            A(Potted + "Potted_Plant_Multicolor1_B1_1x1.webp", 0.68, 0.77, -0.005, -0.01)), solid: true);
        yield return Plant("bush", "Arbusto", DecorShape.Blob, Standing(
            A(Flora + "Bushes/Bush_Green_A1_1x1.webp", 0.935, 0.965, -0.008, 0.003),
            A(Flora + "Bushes/Bush_Green_A2_1x1.webp", 0.955, 0.905, 0.008, 0.003),
            A(Flora + "Bushes/Bush_Green_B1_1x1.webp", 0.98, 0.945, -0.005, 0.008),
            A(Flora + "Bushes/Bush_Green_B2_1x1.webp", 0.87, 0.925, -0.01, 0.003)), solid: true);
        yield return Plant("foliage", "Folhagem", DecorShape.Round, P(
            A(Flora + "Plants/Plant_Green_A1_1x1.webp", 0.535, 0.535, -0.028, -0.018),
            A(Flora + "Plants/Plant_Green_B1_1x1.webp", 0.495, 0.525, -0.013, 0.008),
            A(Flora + "Plants/Plant_Green_D1_1x1.webp", 0.605, 0.6, -0.023, -0.01)), layer: PieceLayer.Clutter);
        yield return Plant("flowers", "Flores", DecorShape.Blob, P(
            A(Flora + "Plants/Plant_Multicolor1_A1_1x1.webp", 0.535, 0.535, -0.028, -0.018),
            A(Flora + "Plants/Plant_Red_B1_1x1.webp", 0.495, 0.525, -0.013, 0.008),
            A(Flora + "Plants/Plant_Yellow_B1_1x1.webp", 0.495, 0.525, -0.013, 0.008)), layer: PieceLayer.Clutter);
        yield return Plant("fern", "Samambaia", DecorShape.Blob, new DecorPart([
            A(Flora + "Plants/Ferns/Fern_Green_A1_2x2.webp", 1.77, 1.675, 0.025, -0.003),
            A(Flora + "Plants/Ferns/Fern_Green_A2_2x2.webp", 1.695, 1.77, -0.013, -0.025)]) { Scale = 0.75 },
            layer: PieceLayer.Clutter);
        yield return Plant("grass-tuft", "Capim", DecorShape.Scatter, P(
            A(Flora + "Grass/Grass_Patch_Green1_A10_1x1.webp", 0.49, 0.395, 0, -0.003),
            A(Flora + "Grass/Grass_Patch_Green1_A11_1x1.webp", 0.775, 0.56, 0.008, -0.005)), layer: PieceLayer.Decal);
        yield return Plant("tree", "Árvore", DecorShape.Round, new DecorPart([
            A(Flora + "Trees/Tree_Green_B1_5x5.webp", 4.62, 4.705, 0.015, -0.013),
            A(Flora + "Trees/Tree_Green_B3_5x5.webp", 4.605, 4.155, 0.028, -0.063),
            A(Flora + "Trees/Tree_Green_C1_5x5.webp", 4.565, 4.535, -0.068, 0.028)]) { Scale = 0.62, Shadow = true },
            solid: true);

        // ---------- Cidade ----------
        yield return Role("city-banner", "Estandarte", DecorShape.Banner, new DecorPart([
            A(Flags + "Banners/Flag_Banner_Fabric_Red_Medium_A1_2x1.webp", 1.53, 0.225, 0.005, 0.103),
            A(Flags + "Banners/Flag_Banner_Fabric_Blue_Medium_A1_2x1.webp", 1.53, 0.225, 0.005, 0.103),
            A(Flags + "Banners/Flag_Banner_Fabric_Green_Medium_A1_2x1.webp", 1.53, 0.225, 0.005, 0.103)])
            { Scale = 1.3, Shadow = true }, anchor: DecorAnchor.WallMount, overlap: 0.02);
        yield return Role("pennant", "Flâmula", DecorShape.Box, new DecorPart([
            A(Flags + "Flag_A_Red_2x1.webp", 1.055, 0.27, -0.033, 0.075),
            A(Flags + "Flag_B_Blue_2x1.webp", 1.105, 0.195, -0.008, 0.003)])
            { Scale = 1.5, Shadow = true });
        yield return Role("bunting", "Bandeirinhas", DecorShape.Box, new DecorPart([
            A(Flags + "Bunting_Flags/Bunting_Flags_Red_A1_1x2.webp", 0.15, 2, -0.005, 0),
            A(Flags + "Bunting_Flags/Bunting_Flags_Blue_A1_1x2.webp", 0.15, 2, -0.005, 0)])
            { Scale = 1.4, Turn = 90 });
        yield return Role("bench-park", "Banco de praça", DecorShape.Pew, Standing(
            A("1|Furniture/Seating/Benches/Bench_Wood_Dark_A1_2x1.webp", 1.57, 0.44),
            A("1|Furniture/Seating/Benches/Bench_Wood_Dark_B1_2x1.webp", 1.55, 0.57)),
            solid: true, anchor: DecorAnchor.Wall);
        yield return Role("lamp-post", "Poste de luz", DecorShape.Octagon, new DecorPart([
            A("1|Lightsources/Lamps/Lamp_Posts/Lamp_Pillar_Stone_Earthy_A_Gray_1x1.webp", 0.27, 0.28),
            A("1|Lightsources/Lamps/Lamp_Posts/Lamp_Pillar_Stone_Earthy_C_Gray_1x1.webp", 0.29, 0.29)])
            { Scale = 1.5, Shadow = true }, solid: true);
        yield return Role("market-cart", "Carroça", DecorShape.Box, new DecorPart([
            A("1|Vehicles/Carts_and_Wagons/Filled/Cart_Wood_Dark_Filled_A1_2x3.webp", 1.66, 2.96),
            A("1|Vehicles/Carts_and_Wagons/Filled/Cart_Wood_Dark_Filled_A2_2x3.webp", 1.66, 2.96)])
            { Scale = 0.85, Shadow = true }, solid: true);
        yield return Role("market-stall", "Barraca de feira", DecorShape.Box, new DecorPart([
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Blue_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Green_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Orange_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Purple_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_White_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Beige_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Black_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Awning_Cloths/Striped/Tarp_Awning_Cloth_Red_Striped_A1_2x2.webp",
                1.02, 1.28, 0, -0.005),
            A("1|Structures/Shelters/Awnings/Tarp_Awning_Assembled_Metal_Brass_Beige_A1_2x2.webp",
                1.43, 1.28, 0, -0.005)]) { Scale = 1.3, Shadow = true }, solid: true);
        yield return Role("notice-board", "Quadro de avisos", DecorShape.Banner, P(
            A("1|Decor/Signs_and_Boards/Notice_Board_Wood_Ashen_Filled_A1_3x1.webp", 2.435, 0.165, 0.003, 0.003)),
            anchor: DecorAnchor.WallMount, overlap: 0.05);
        yield return Role("shop-sign", "Placa de loja", DecorShape.Box, Standing(
            A("1|Decor/Signs_and_Boards/Aboard_Shop_Chalk_Wood_Ashen_A1_1x1.webp", 0.49, 0.495, 0, 0.003)));
    }

    /// <summary>Os pincéis de planta.</summary>
    public static IReadOnlyList<PropBrush> PlantBrushes =>
        Brushes("plant-pot", "bush", "foliage", "flowers", "fern", "grass-tuft", "tree");

    /// <summary>Os pincéis de peças de cidade.</summary>
    public static IReadOnlyList<PropBrush> CityBrushes => Brushes(
        "city-banner", "pennant", "bunting", "fountain", "bench-park", "lamp-post", "market-stall", "market-cart",
        "notice-board", "shop-sign");

    private static List<PropBrush> Brushes(params string[] ids) =>
        ids.Select(id => new PropBrush(id, Get(id).Name)).ToList();
}
