using Assignment.Worker.Rules;
using Shared.Contracts.Enums;
using Xunit;

namespace SupportTicketSystem.Tests;

public class AssignmentRuleEngineTests
{
    [Fact]
    public void Evaluate_CriticalPriority_AssignsToSreLead()
    {
        var decision = AssignmentRuleEngine.Evaluate("General inquiry", "Need help soon", TicketPriority.Critical);
        Assert.Equal("SRE / Incident", decision.Group);
        Assert.Equal("agent-sre-lead", decision.Assignee);
    }

    [Fact]
    public void Evaluate_SecurityKeyword_AssignsToSecurityGroup()
    {
        var decision = AssignmentRuleEngine.Evaluate("Không thể đăng nhập", "Quên mật khẩu tài khoản", TicketPriority.Medium);
        Assert.Equal("Security & Auth", decision.Group);
        Assert.Equal("agent-sec-01", decision.Assignee);
    }

    [Fact]
    public void Evaluate_BillingKeyword_AssignsToBillingGroup()
    {
        var decision = AssignmentRuleEngine.Evaluate("Lỗi thanh toán", "Hóa đơn bị trừ hai lần", TicketPriority.High);
        Assert.Equal("Billing Support", decision.Group);
        Assert.Equal("agent-billing-lead", decision.Assignee);
    }

    [Fact]
    public void Evaluate_HighPriorityWithoutKeyword_AssignsToTier2()
    {
        var decision = AssignmentRuleEngine.Evaluate("Yêu cầu tư vấn", "Cần hỗ trợ nhanh", TicketPriority.High);
        Assert.Equal("Tier-2 Escalation", decision.Group);
        Assert.Equal("agent-t2-01", decision.Assignee);
    }

    [Fact]
    public void Evaluate_Default_AssignsToGeneralSupport()
    {
        var decision = AssignmentRuleEngine.Evaluate("Câu hỏi chung", "Làm sao đổi giao diện?", TicketPriority.Low);
        Assert.Equal("General Support", decision.Group);
        Assert.Equal("agent-gen-01", decision.Assignee);
    }
}
