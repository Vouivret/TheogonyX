using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

public class VillageTests
{
    private const double Tolerance = 0.001;

    // 受け入れ条件の例: 1 マス 25 m、地域の左上がマス (12, 24)、地域は 12 × 12、東西 1 周 192 列
    private static readonly VillageProjection Projection = new(TileMeters: 25, OriginColumn: 12, OriginRow: 24, RegionSize: 12, Circumference: 192);

    // 予言者の最初の地域（陸）の村
    private static VillageTerrain Terrain(int seed = 7)
    {
        var world = PlanetGenerator.Generate(PlanetTests.Rules, PlanetTests.World, 2);
        return new VillageTerrain(world, world.ProphetRegion, TileType.Grassland, seed, tileMeters: 25, surroundMeters: 300);
    }

    [Fact]
    [Trait("TS", "TS-camera-views-019")]
    public void ToMetersとProject_マスの位置_村の座標と画面の点になり逆に戻る()
    {
        var (x, y) = Projection.ToMeters(14, 25);
        var (screenX, screenY) = VillageProjection.Project(x, y, 0);

        Assert.Equal(300, Projection.Size, Tolerance);
        Assert.Equal(50, x, Tolerance);
        Assert.Equal(25, y, Tolerance);
        Assert.Equal(17.678, screenX, Tolerance);
        Assert.Equal(26.517, screenY, Tolerance);
        var (column, row) = Projection.ToTile(x, y);
        Assert.Equal(14, column, Tolerance);
        Assert.Equal(25, row, Tolerance);
    }

    [Fact]
    [Trait("TS", "TS-camera-views-019")]
    public void ToMeters_東西のつなぎ目の向こうのマス_村の近くの座標になる()
    {
        var edge = new VillageProjection(25, 0, 0, 12, 192);

        var (x, _) = edge.ToMeters(191, 0);

        Assert.Equal(-25, x, Tolerance);
        Assert.Equal(191, edge.ToTile(x, 0).Column, Tolerance);
    }

    [Theory]
    [Trait("TS", "TS-camera-views-025")]
    [InlineData(150, 150, 18, 30)]
    [InlineData(-400, 150, 12, 30)]
    [InlineData(900, 900, 23.9996, 35.9996)]
    public void ToTileInside_村の外の点も_その地域のマスになる(double x, double y, double column, double row)
    {
        var tile = Projection.ToTileInside(x, y);

        Assert.Equal(column, tile.Column, Tolerance);
        Assert.Equal(row, tile.Row, Tolerance);
    }

    [Fact]
    [Trait("TS", "TS-camera-views-025")]
    public void Centre_地域の真ん中のマスの座標になる()
    {
        Assert.Equal(17.5, Projection.Centre.Column, Tolerance);
        Assert.Equal(29.5, Projection.Centre.Row, Tolerance);
    }

    [Theory]
    [Trait("TS", "TS-camera-views-020")]
    [InlineData(50, 25, 0)]
    [InlineData(-120, 340, 0)]
    [InlineData(150, 150, 12)]
    public void Pick_村の点を画面にした点_同じ村の座標に戻る(double x, double y, double height)
    {
        var (screenX, screenY) = VillageProjection.Project(x, y, height);

        var picked = VillageProjection.Pick(screenX, screenY, 20, (_, _) => height);

        Assert.Equal(x, picked.X, 0.01);
        Assert.Equal(y, picked.Y, 0.01);
    }

    [Fact]
    [Trait("TS", "TS-camera-views-021")]
    public void Terrain_同じシードと地域_同じ高さと木の位置になる()
    {
        var (first, second) = (Terrain(), Terrain());

        Assert.NotEmpty(first.Plants());
        Assert.Equal(first.Plants(), second.Plants());
        Assert.Equal(first.HeightAt(37, 212), second.HeightAt(37, 212));
        Assert.Equal(first.HeightAt(-180, -90), second.HeightAt(-180, -90));
        Assert.NotEqual(first.Plants(), Terrain(seed: 8).Plants());
    }

    [Fact]
    [Trait("TS", "TS-camera-views-022")]
    public void SetPads_建物の中心_まわりが平らになり水と草木が無い()
    {
        var terrain = Terrain();
        var plant = terrain.Plants().First(item => item.X is > 0 and < 300 || item.Y is > 0 and < 300);

        var changed = terrain.SetPads([(plant.X, plant.Y)]);

        Assert.True(changed);
        Assert.Equal(terrain.HeightAt(plant.X, plant.Y), terrain.HeightAt(plant.X + 10, plant.Y - 10), Tolerance);
        Assert.True(terrain.WaterEdge(plant.X, plant.Y) > 0);
        Assert.DoesNotContain(plant, terrain.Plants());
        Assert.False(terrain.SetPads([(plant.X, plant.Y)]));
    }

    [Theory]
    [Trait("TS", "TS-camera-views-023")]
    [InlineData(-1)]
    [InlineData(100000)]
    public void Terrain_範囲の外の地域の番号_例外になる(int region)
    {
        var world = PlanetGenerator.Generate(PlanetTests.Rules, PlanetTests.World, 2);

        Assert.False(VillageTerrain.IsRegion(world, region));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VillageTerrain(world, region, TileType.Grassland, 1, 25, 300));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-031")]
    public void SetPads_川の上の建物_川が建物をよけて曲がり途切れない()
    {
        var (terrain, pad) = RiverVillage();

        terrain.SetPads([pad]);

        for (var angle = 0; angle < 360; angle += 30)
        {
            var radians = angle * Math.PI / 180;
            Assert.True(terrain.WaterEdge(pad.X + (20 * Math.Cos(radians)), pad.Y + (20 * Math.Sin(radians))) > 0);
        }
        Assert.True(HasWater(terrain, pad.X, pad.Y));
        Assert.True(HasWater(terrain, pad.X, pad.Y - 150));
        Assert.True(HasWater(terrain, pad.X, pad.Y + 150));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-031")]
    public void SetPads_川をはさんで60m離れた2軒_川が2軒の間を通り途切れない()
    {
        var (terrain, pad) = RiverVillage();
        (double X, double Y) west = (pad.X - 30, pad.Y);
        (double X, double Y) east = (pad.X + 30, pad.Y);

        terrain.SetPads([west, east]);

        foreach (var house in new[] { west, east })
        {
            for (var angle = 0; angle < 360; angle += 30)
            {
                var radians = angle * Math.PI / 180;
                Assert.True(terrain.WaterEdge(house.X + (20 * Math.Cos(radians)), house.Y + (20 * Math.Sin(radians))) > 0);
            }
        }
        Assert.Contains(Enumerable.Range(-8, 17), dx => terrain.WaterEdge(pad.X + dx, pad.Y) < 0);
        Assert.True(HasWater(terrain, pad.X, pad.Y - 150));
        Assert.True(HasWater(terrain, pad.X, pad.Y + 150));
    }

    // 海の無い地域の水資源を 50（川はあって、池は無い）にした村のうち、村の真ん中の行を川が横切る最初の村と、その川の真ん中
    private static (VillageTerrain Terrain, (double X, double Y) Pad) RiverVillage()
    {
        var world = PlanetGenerator.Generate(PlanetTests.Rules, PlanetTests.World, 2);
        for (var region = 0; region < world.Grid.Count; region++)
        {
            world.Values[region] = world.Values[region] with { WaterAmount = 50f };
            var terrain = new VillageTerrain(world, region, TileType.Grassland, 7, tileMeters: 25, surroundMeters: 300);
            var allLand = Enumerable.Range(0, world.RegionSize * world.RegionSize).All(
                tile => world.IsLandAt(terrain.Projection.OriginColumn + (tile % world.RegionSize), terrain.Projection.OriginRow + (tile / world.RegionSize)));
            if (allLand && RiverPoint(terrain, 150) is { } pad)
            {
                return (terrain, pad);
            }
        }
        throw new InvalidOperationException("川のある村が無い");
    }

    // 村の中の、ある行で、両側が陸の細い水（川）の真ん中。無ければ null
    private static (double X, double Y)? RiverPoint(VillageTerrain terrain, double y)
    {
        for (var x = -60.0; x < 360; x += 1)
        {
            if (terrain.WaterEdge(x, y) < 0 && terrain.WaterEdge(x - 20, y) > 0)
            {
                var end = x;
                while (terrain.WaterEdge(end, y) < 0)
                {
                    end += 1;
                }
                if (end - x < 20)
                {
                    return ((x + end) / 2, y);
                }
            }
        }
        return null;
    }

    // 建物の中心の東西 120 m の中に、水がある
    private static bool HasWater(VillageTerrain terrain, double x, double y) =>
        Enumerable.Range(-120, 241).Any(dx => terrain.WaterEdge(x + dx, y) < 0);
}
