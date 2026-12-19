using FluentAssertions;
using Warhammer.Models.Crusade;
using Warhammer.Services.Crusade;

namespace Warhammer.Tests.Crusade;

public class CardRosterTests
{
    [Fact]
    public void Card_without_source_uses_the_army_roster() =>
        CardRoster.For(new OrderOfBattle { PlayerId = "p1" }, new CrusadeUnitCard()).Should().Be("p1");

    [Fact]
    public void Card_with_source_uses_its_own_roster() =>
        CardRoster.For(new OrderOfBattle { PlayerId = "p1" }, new CrusadeUnitCard { SourceRosterId = "p3" }).Should().Be("p3");
}
