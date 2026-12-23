using Shared.Contracts.Enums;

namespace Assignment.Worker.Rules;

public sealed record AssignmentDecision(string Group, string Assignee, string Reason);

public static class AssignmentRuleEngine
{
    private static readonly string[] SecurityKeywords =
    [
        "password", "login", "auth", "2fa", "mfa", "token", "account", "locked",
        "mật khẩu", "đăng nhập", "bảo mật", "tài khoản", "bị khóa"
    ];

    private static readonly string[] BillingKeywords =
    [
        "billing", "payment", "invoice", "refund", "charge", "card", "subscription",
        "thanh toán", "hóa đơn", "hoàn tiền", "gói cước", "trừ tiền"
    ];

    private static readonly string[] IncidentKeywords =
    [
        "outage", "down", "crash", "500", "timeout", "database", "production", "urgent",
        "sập", "lỗi hệ thống", "không truy cập", "mất kết nối", "khẩn cấp"
    ];

    public static AssignmentDecision Evaluate(string title, string description, TicketPriority priority)
    {
        var text = $"{title} {description}".ToLowerInvariant();

        if (ContainsAny(text, IncidentKeywords) || priority == TicketPriority.Critical)
        {
            return new AssignmentDecision(
                Group: "SRE / Incident",
                Assignee: priority == TicketPriority.Critical ? "agent-sre-lead" : "agent-sre-01",
                Reason: priority == TicketPriority.Critical
                    ? "Matched Critical priority rule."
                    : "Matched system incident/outage keyword rule.");
        }

        if (ContainsAny(text, SecurityKeywords))
        {
            return new AssignmentDecision(
                Group: "Security & Auth",
                Assignee: priority == TicketPriority.High ? "agent-sec-lead" : "agent-sec-01",
                Reason: "Matched authentication/security keyword rule.");
        }

        if (ContainsAny(text, BillingKeywords))
        {
            return new AssignmentDecision(
                Group: "Billing Support",
                Assignee: priority == TicketPriority.High ? "agent-billing-lead" : "agent-billing-01",
                Reason: "Matched billing/payment keyword rule.");
        }

        if (priority == TicketPriority.High)
        {
            return new AssignmentDecision(
                Group: "Tier-2 Escalation",
                Assignee: "agent-t2-01",
                Reason: "Matched High priority escalation rule.");
        }

        return new AssignmentDecision(
            Group: "General Support",
            Assignee: "agent-gen-01",
            Reason: "Assigned to default general support queue.");
    }

    private static bool ContainsAny(string text, string[] keywords)
        => keywords.Any(k => text.Contains(k, StringComparison.Ordinal));
}
