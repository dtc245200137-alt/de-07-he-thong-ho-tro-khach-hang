param(
    [string]$ApiBaseUrl = "http://localhost:5080",
    [string]$NotificationBaseUrl = "http://localhost:5081"
)

$ErrorActionPreference = "Stop"

Write-Host "=== 1. Health checks ===" -ForegroundColor Cyan
$apiHealth = Invoke-RestMethod -Uri "$ApiBaseUrl/health" -Method Get
Write-Host "Support.Api: $($apiHealth.status)"
$notifHealth = Invoke-RestMethod -Uri "$NotificationBaseUrl/health" -Method Get
Write-Host "Notification.Service: $($notifHealth.status)"

Write-Host "`n=== 2. Create ticket (with CorrelationId) ===" -ForegroundColor Cyan
$corrId = "smoke-" + [guid]::NewGuid().ToString("N").Substring(0, 12)
$headers = @{ "X-Correlation-Id" = $corrId }
$body = @{
    requesterId   = "alice"
    requesterName = "Nguyen Alice"
    title         = "Khong the dang nhap he thong"
    description   = "Bao loi mat khau va 2FA khong hop le"
    priority      = "High"
} | ConvertTo-Json

$created = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets" -Method Post -Headers $headers -ContentType "application/json" -Body $body
Write-Host "Created Ticket ID: $($created.id), Status: $($created.status), CorrelationId: $corrId"

Write-Host "`n=== 3. Wait for Assignment.Worker to assign ticket ===" -ForegroundColor Cyan
Start-Sleep -Seconds 3
$detail = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets/$($created.id)" -Method Get
Write-Host "After Worker -> Status: $($detail.status), Group: $($detail.assignedGroup), Assignee: $($detail.assignee)"

if ($detail.status -ne "Assigned") {
    throw "Expected ticket status 'Assigned' but got '$($detail.status)'."
}

Write-Host "`n=== 4. Transition Assigned -> InProgress -> Resolved ===" -ForegroundColor Cyan
$inProgressBody = @{ status = "InProgress"; actor = "agent-sec-lead"; note = "Dang kiem tra tai khoan" } | ConvertTo-Json
$step1 = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets/$($created.id)/status" -Method Patch -Headers $headers -ContentType "application/json" -Body $inProgressBody
Write-Host "Step 1 -> Status: $($step1.status)"

$resolvedBody = @{ status = "Resolved"; actor = "agent-sec-lead"; note = "Da reset 2FA thanh cong" } | ConvertTo-Json
$step2 = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets/$($created.id)/status" -Method Patch -Headers $headers -ContentType "application/json" -Body $resolvedBody
Write-Host "Step 2 -> Status: $($step2.status)"

Write-Host "`n=== 5. Verify user tickets endpoint ===" -ForegroundColor Cyan
$userTickets = Invoke-RestMethod -Uri "$ApiBaseUrl/users/alice/tickets" -Method Get
Write-Host "Alice total tickets: $($userTickets.Count)"

Write-Host "`n=== 6. Verify TicketHistory count ===" -ForegroundColor Cyan
$finalDetail = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets/$($created.id)" -Method Get
Write-Host "History records: $($finalDetail.history.Count)"

Write-Host "`n=== 7. Verify recent notifications in Notification.Service ===" -ForegroundColor Cyan
Start-Sleep -Seconds 1
$recent = Invoke-RestMethod -Uri "$NotificationBaseUrl/notifications/recent?userId=alice&limit=10" -Method Get
Write-Host "Recent notifications for alice: $($recent.Count)"

Write-Host "`nALL SMOKE TESTS PASSED!" -ForegroundColor Green
