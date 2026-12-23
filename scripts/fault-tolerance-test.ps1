param(
    [string]$ApiBaseUrl = "http://localhost:5080"
)

$ErrorActionPreference = "Stop"

Write-Host "=== Fault-Tolerance Test: Stop assignment-worker while Support.Api stays UP ===" -ForegroundColor Yellow
docker compose stop assignment-worker

$body = @{
    requesterId   = "bob"
    requesterName = "Tran Bob"
    title         = "Loi thanh toan hoa don khi worker tam dung"
    description   = "Kiem tra co che buffer message trong RabbitMQ"
    priority      = "Medium"
} | ConvertTo-Json

$created = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets" -Method Post -ContentType "application/json" -Body $body
Write-Host "Created ticket while Worker is STOPPED -> ID: $($created.id), Status: $($created.status)"

Start-Sleep -Seconds 2
$checkBefore = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets/$($created.id)" -Method Get
Write-Host "Status while Worker stopped: $($checkBefore.status) (expected: New)"

Write-Host "`n=== Restarting assignment-worker to process buffered message ===" -ForegroundColor Cyan
docker compose start assignment-worker
Start-Sleep -Seconds 8

$checkAfter = Invoke-RestMethod -Uri "$ApiBaseUrl/tickets/$($created.id)" -Method Get
Write-Host "Status after Worker recovered: $($checkAfter.status), Group: $($checkAfter.assignedGroup), Assignee: $($checkAfter.assignee)"

if ($checkAfter.status -eq "Assigned") {
    Write-Host "`nFAULT-TOLERANCE TEST PASSED! Buffered message was processed after recovery." -ForegroundColor Green
} else {
    Write-Host "`nTicket status is still '$($checkAfter.status)'. Check 'docker compose logs assignment-worker'." -ForegroundColor Red
    exit 1
}
