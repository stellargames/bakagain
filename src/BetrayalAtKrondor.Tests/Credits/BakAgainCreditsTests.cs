namespace BetrayalAtKrondor.Tests.Credits;

using GameData.Resources.Credits;
using Xunit;

public class BakAgainCreditsTests {
    [Fact]
    public void TheRemakesCreditsNameItsLeadAndTesterThenLeaveAGap() {
        var lines = BakAgainCredits.Lines;
        Assert.Contains(lines, l => l.Role == "BAK-AGAIN LEAD:" && l.Name == "Joris van Eijden");
        Assert.Contains(lines, l => l.Role == "BAK-AGAIN TESTING:" && l.Name == "Rory Dekker");
        Assert.Equal("", lines[^1].Role + lines[^1].Name);   // a spacer before the original's first credit
    }
}
