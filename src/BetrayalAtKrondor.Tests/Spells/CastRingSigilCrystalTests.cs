namespace BetrayalAtKrondor.Tests.Spells;

using System;
using System.Collections.Generic;
using System.Linq;
using GameData.Resources.Spells;
using Xunit;

/// <summary>The Enhanced figure's ends lie on the ring's crystals (owner, 2026-12-14).</summary>
public class CastRingSigilCrystalTests {
    // RING.DAT's circle: 30 crystals round (360, 369) at 277, the first 5 degrees right of the top.
    private static readonly List<RingPosition> Ring = Enumerable.Range(0, 30).Select(i => new RingPosition {
        X = (int)Math.Round(360 + 277 * Math.Sin((5 + i * 12) * Math.PI / 180)),
        Y = (int)Math.Round(369 - 277 * Math.Cos((5 + i * 12) * Math.PI / 180)),
    }).ToList();

    [Theory]
    [InlineData(0, 1)] [InlineData(1, 0)] [InlineData(2, 0)] [InlineData(3, 0)] [InlineData(4, 0)] [InlineData(5, 2)]
    public void EveryEndIsOnItsOwnCrystal_TheInnerOnesAreNot(int school, int inner) {
        (float X, float Y)[] points = CastRingSigil.OnCrystals(school, Ring);
        bool OnCrystal((float X, float Y) p) => Ring.Any(r => r.X == p.X && r.Y == p.Y);

        Assert.Equal(inner, points.Count(p => !OnCrystal(p)));
        // No two ends that were apart share a crystal, and two that were one still are.
        Assert.Equal(Enumerable.Range(0, 6).Select(v => (CastRingSigil.VertexX[school][v], CastRingSigil.VertexY[school][v])).Distinct().Count(),
            points.Distinct().Count());
    }

    [Fact]
    public void AStraightLineThroughAnInnerPointStaysStraight() {
        (float X, float Y)[] p = CastRingSigil.OnCrystals(0, Ring);   // 4 - 5 - 0 is one line
        double cross = (p[0].X - p[4].X) * (p[5].Y - p[4].Y) - (p[0].Y - p[4].Y) * (p[5].X - p[4].X);
        double off = Math.Abs(cross) / Math.Sqrt(Math.Pow(p[0].X - p[4].X, 2) + Math.Pow(p[0].Y - p[4].Y, 2));
        Assert.True(off < 5, $"{off:0.0} canonical units off the line, an original pixel is 5");
    }
}
