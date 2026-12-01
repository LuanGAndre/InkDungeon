namespace InkDungeon.Core;

/// <summary>
/// Os achados de cada sala: depois da receita, um sorteio acrescenta peças que combinam com ela. É o que
/// faz duas salas do mesmo tipo saírem diferentes. Peças de mesa ou de mão (comida, livros, ferramentas
/// pequenas) ficam só nos pincéis: soltas no chão parecem bagunça.
/// </summary>
internal sealed partial class DecorRoomPainter
{
    internal static readonly IReadOnlyDictionary<DecorTheme, string[]> ExtraPieces = WithAcervo(
        new Dictionary<DecorTheme, string[]>
        {
            [DecorTheme.Storeroom] = ["amphora", "clay-pot", "wheelbarrow", "churn", "hay-bale", "basket", "bucket", "full-sack", "parcel", "covered-goods", "jug", "cloth-bolt", "toolbox", "broom", "stick-bundle", "carry-box", "filled-crate", "stored-goods", "plank", "d-winemaking", "d-milk", "x-strongbox", "r-woodpile", "d-rolledrug", "w-fishtrap"],
            [DecorTheme.Kitchen] = ["clay-pot", "amphora", "churn", "cabbages", "fish-pile", "basket", "bucket", "jug", "cook-stove", "filled-crate", "wood-chair", "d-metalpot", "d-firewood", "w-pumpkin"],
            [DecorTheme.Tavern] = ["lute", "drum", "clay-pot", "jug", "pad-stool", "round-table", "square-table", "wood-chair", "long-table", "side-table", "i-keys", "o-trophy", "o-board", "d-firewood"],
            [DecorTheme.Bedroom] = ["bathtub", "writing-desk", "lute", "armchair", "couch", "ottoman", "stocked-cupboard", "room-divider", "rag", "chest-drawers", "mirror", "side-table", "rug-round", "wood-chair", "n-cradle", "n-basin", "o-curtain", "o-painting", "f-doublebed", "f-fancyarmchair", "f-dresser"],
            [DecorTheme.Quarters] = ["writing-desk", "bathtub", "drum", "armchair", "pad-stool", "hammock", "gear-pack", "rag", "chest-drawers", "wood-chair", "rug-round", "side-table", "n-basin", "o-clock", "f-bedroll", "f-cupboard"],
            [DecorTheme.Library] = ["writing-desk", "alchemy-set", "book-stand", "armchair", "stocked-shelf", "easel", "bookcase-set", "plain-desk", "wood-chair", "rug-round", "coffee-table", "o-sphere", "x-telescope", "o-bust", "o-painting", "o-board", "f-fancydesk", "f-orrery", "f-glasstable", "f-chaise"],
            [DecorTheme.Armory] = ["pole-rack", "smith-forge", "bellows", "quench-trough", "armor-pile", "target-dummy", "siege-weapon", "toolbox", "mannequin", "w-crucible", "w-chimney"],
            [DecorTheme.GuardPost] = ["pole-rack", "drum", "gear-pack", "armor-pile", "wood-chair", "o-board"],
            [DecorTheme.Barracks] = ["pole-rack", "drum", "hammock", "gear-pack", "armor-pile", "target-dummy", "chest-drawers", "f-bedroll"],
            [DecorTheme.GreatHall] = ["hero-statue", "loom", "drum", "display-case", "couch", "armchair", "easel", "stone-column", "fancy-chair", "candelabrum", "long-table", "rug-round", "vase", "o-trophy", "o-painting", "o-curtain", "i-keys", "o-bust", "f-fancycouch", "f-fancybench", "d-plaque"],
            [DecorTheme.Ritual] = ["alchemy-set", "alchemy-cauldron", "book-stand", "candelabrum", "blood-pool"],
            [DecorTheme.Chapel] = ["amphora", "book-stand", "candelabrum", "fancy-bench", "o-curtain", "i-keys"],
            [DecorTheme.Crypt] = ["amphora", "clay-pot", "wood-coffin", "tombstone", "candelabrum", "dwarf-tomb", "r-rubblestone"],
            [DecorTheme.Courtyard] = ["hay-bale", "wheelbarrow", "hero-statue", "bucket", "farm-tool", "stick-bundle", "target-dummy", "sign-post", "tree-stump", "t-well", "t-wagonwheel", "d-husbandry", "d-drinkfountain", "d-emptyfountain"],
            [DecorTheme.CaveLair] = ["mine-cart", "camp-fire", "camp-tent", "gear-pack", "glow-plant", "fey-mushroom", "rag", "small-bone", "beast-bone", "beast-skull", "crystal-cluster", "big-boulder", "stone-spike", "ore", "spider-cocoon", "under-mushroom", "giant-egg", "w-burrow", "w-furpelt", "v-rock", "w-tracks", "w-root", "r-rubblestone", "n-mossrock", "w-minetrack", "n-puddle"],
            [DecorTheme.Crossroads] = ["camp-fire", "gear-pack", "stick-bundle", "sign-post", "d-firewood"],
            [DecorTheme.Market] = ["fish-pile", "fish-rack", "wheelbarrow", "loom", "clay-pot", "cabbages", "amphora", "basket", "full-sack", "parcel", "cloth-bolt", "jug", "filled-crate", "carry-box", "awning-cloth", "d-milk", "d-winemaking", "d-reservoir", "w-net", "w-fishtrap", "d-shelter", "w-pumpkin"],
            [DecorTheme.Plaza] = ["hero-statue", "drum", "basket", "easel", "sign-post", "fancy-bench", "railing", "t-statue", "t-sundial", "t-well", "d-streetlamp", "d-drinkfountain"],
            [DecorTheme.Sanctuary] = ["candelabrum", "vase", "stone-column", "o-bust"],
            [DecorTheme.ThroneRoom] = ["candelabrum", "vase", "stone-column", "o-curtain", "t-statue", "f-fancybench", "t-coins"],
            [DecorTheme.LordTomb] = ["candelabrum", "vase", "dwarf-head"],
            [DecorTheme.Ossuary] = ["small-bone", "beast-bone"],
            [DecorTheme.Prison] = ["shackles", "iron-cage", "r-brick"],
            [DecorTheme.FungalGrotto] = ["under-mushroom", "giant-mushroom", "red-crystal", "blue-crystal", "green-crystal", "w-forestmushroom", "w-moss", "n-puddle"],
            [DecorTheme.TreasureVault] = ["t-coins", "t-ingots"],
            [DecorTheme.Garden] = ["cabbages", "hay-pile", "scarecrow", "wheelbarrow", "watering-can", "farm-tool", "basket", "jungle-flower", "fey-flower", "stick-bundle", "tree-stump", "tree-log", "railing", "fancy-bench", "w-wildflower", "w-bush", "w-plant", "w-longgrass", "w-greentree", "t-statue", "t-sundial", "t-birdbath", "t-well", "w-pumpkin", "n-jungleflora", "n-puddle"],
        });

    private static IReadOnlyDictionary<DecorTheme, string[]> WithAcervo(Dictionary<DecorTheme, string[]> pieces)
    {
        foreach (var theme in DecorCatalog.AcervoThemes)
            pieces[theme.Key] = [.. pieces.GetValueOrDefault(theme.Key) ?? [], .. theme];
        return pieces;
    }

    /// <summary>De nenhum a alguns achados, mais nas salas grandes.</summary>
    public void Extras(DecorTheme theme)
    {
        if (!ExtraPieces.TryGetValue(theme, out var pieces)) return;

        var wanted = Rng.Between(0, Math.Clamp((int)(Area / 35) + 1, 1, 4));
        var pool = pieces.ToList();
        Rng.Shuffle(pool);
        foreach (var id in pool.Take(wanted))
        {
            var role = R(id);
            if (role.Anchor == DecorAnchor.Wall) PlaceOnWall(id);
            else if (!role.Solid) AlongRock(id, Rng.Between(1, 2), 1.2);
            else if (!InAnyCorner(id)) Loose(id, 1, Math.Max(role.MaxSize.Width, role.MaxSize.Height) / 2 + 0.3);
        }
    }
}
