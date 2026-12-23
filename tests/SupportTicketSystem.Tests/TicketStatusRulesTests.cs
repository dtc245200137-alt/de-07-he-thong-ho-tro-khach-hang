using Shared.Contracts.Constants;
using Shared.Contracts.Enums;
using Xunit;

namespace SupportTicketSystem.Tests;

public class TicketStatusRulesTests
{
    [Theory]
    [InlineData(TicketStatus.New, TicketStatus.Assigned)]
    [InlineData(TicketStatus.Assigned, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Resolved)]
    public void CanTransition_ValidTransitions_ReturnsTrue(TicketStatus current, TicketStatus next)
    {
        Assert.True(TicketRules.CanTransition(current, next));
    }

    [Theory]
    [InlineData(TicketStatus.New, TicketStatus.New)]
    [InlineData(TicketStatus.New, TicketStatus.InProgress)]
    [InlineData(TicketStatus.New, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Assigned, TicketStatus.New)]
    [InlineData(TicketStatus.Assigned, TicketStatus.Resolved)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Assigned)]
    [InlineData(TicketStatus.Resolved, TicketStatus.InProgress)]
    public void CanTransition_InvalidTransitions_ReturnsFalse(TicketStatus current, TicketStatus next)
    {
        Assert.False(TicketRules.CanTransition(current, next));
    }
}
