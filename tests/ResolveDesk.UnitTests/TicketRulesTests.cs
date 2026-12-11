using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;

namespace ResolveDesk.UnitTests;

public class TicketRulesTests
{
    [Theory]
    [InlineData("abcd")]
    [InlineData("")]
    [InlineData("   ")]
    public void Title_shorter_than_five_characters_is_rejected(string title)
    {
        var errors = TicketRules.Validate(title, "A valid description.");

        Assert.Contains(errors, error => error.Contains("title", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Title_longer_than_150_characters_is_rejected()
    {
        var errors = TicketRules.Validate(new string('a', 151), "A valid description.");

        Assert.Contains(errors, error => error.Contains("title", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("")]
    [InlineData("   ")]
    public void Description_shorter_than_ten_characters_is_rejected(string description)
    {
        var errors = TicketRules.Validate("Printer is broken", description);

        Assert.Contains(errors, error => error.Contains("description", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Description_longer_than_5000_characters_is_rejected()
    {
        var errors = TicketRules.Validate("Printer is broken", new string('a', 5001));

        Assert.Contains(errors, error => error.Contains("description", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Valid_text_has_no_errors()
    {
        var errors = TicketRules.Validate("Printer is broken", "The office printer refuses to print anything.");

        Assert.Empty(errors);
    }

    [Fact]
    public void New_ticket_starts_unassigned_normal_and_due_from_the_normal_policy()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var policy = new SlaPolicy { Priority = Priority.Normal, FirstResponseMinutes = 480, ResolutionMinutes = 4320 };

        var ticket = Ticket.Create(
            "Printer is broken",
            "The office printer refuses to print anything.",
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            now,
            policy);

        Assert.Equal(TicketStatus.New, ticket.Status);
        Assert.Equal(Priority.Normal, ticket.Priority);
        Assert.Null(ticket.AssigneeId);
        Assert.Equal(now.AddHours(8), ticket.FirstResponseDueAt);
        Assert.Equal(now.AddHours(72), ticket.ResolutionDueAt);
        Assert.Equal(now, ticket.CreatedAt);
        Assert.Equal(0, ticket.PausedSeconds);
    }
}
