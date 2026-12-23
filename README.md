# Đề tài 07 — Hệ thống hỗ trợ yêu cầu khách hàng (Distributed Systems)

Hệ thống tiếp nhận và xử lý yêu cầu hỗ trợ khách hàng xây dựng theo kiến trúc hướng sự kiện (Event-Driven Architecture) trên nền tảng **.NET 10 (`net10.0`)**, **ASP.NET Core Minimal API**, **RabbitMQ**, **SignalR**, **PostgreSQL (EF Core)** và **Docker Compose**.

## 1. Kiến trúc hệ thống

```mermaid
flowchart LR
    Client["Client.Web (SPA + SignalR JS)\n:5085"] -->|REST HTTP| Api["Support.Api (Minimal API)\n:5080"]
    Api -->|EF Core| Db[("PostgreSQL\nTickets / TicketHistory / ProcessedEvents\n:5432")]
    Api -->|Publish TicketCreated / StatusChanged| Exchange["RabbitMQ\nsupport.events (topic)\n:5672 / :15672"]
    Exchange -->|ticket.created| AssignQ["ticket.assignment.queue"]
    AssignQ --> Worker["Assignment.Worker\n(Rule Engine + Idempotency)\n:5082"]
    Worker -->|Update Ticket + History + ProcessedEvents| Db
    Worker -->|Publish TicketAssigned| Exchange
    Exchange -->|ticket.*| NotifQ["ticket.notification.queue"]
    NotifQ --> Notif["Notification.Service\n(SignalR Hub)\n:5081"]
    Notif -->|SignalR WebSocket| Client
    Worker -.->|Retry -> DLQ| Dlq1["ticket.assignment.dlq"]
    Notif -.->|Retry -> DLQ| Dlq2["ticket.notification.dlq"]
```

## 2. Cấu trúc thư mục

```text
support-ticket-system/
├── SupportTicketSystem.sln
├── Directory.Build.props
├── .env.example
├── docker-compose.yml
├── db/
│   └── init.sql
├── docs/
│   └── BAO-CAO.md
├── scripts/
│   ├── smoke-test.ps1
│   └── fault-tolerance-test.ps1
├── src/
│   ├── Shared.Contracts/        # Enums, DTOs, Events, Constants, RabbitMQ topology
│   ├── Support.Infrastructure/  # EF Core DbContext & Entities (Tickets, TicketHistory, ProcessedEvents)
│   ├── Support.Api/             # Minimal API + CorrelationId middleware + RabbitMQ publisher
│   ├── Assignment.Worker/       # BackgroundService consumer + Rule Engine + Idempotency + Retry/DLQ
│   ├── Notification.Service/    # SignalR Hub + RabbitMQ consumer + Retry/DLQ + /notifications/recent
│   └── Client.Web/              # Web dashboard served via ASP.NET Core (/config.json from env vars)
└── tests/
    └── SupportTicketSystem.Tests/
```

## 3. Hướng dẫn cài đặt & chạy nhanh (Windows PowerShell + Docker Desktop)

### Bước 1: Tạo file `.env` từ `.env.example`
```powershell
Copy-Item .env.example .env
```

### Bước 2: Build và khởi chạy toàn bộ hệ thống
```powershell
docker compose up --build -d
```

### Bước 3: Kiểm tra trạng thái container & health check
```powershell
docker compose ps
```

Các địa chỉ truy cập mặc định:
- **Web Dashboard (`Client.Web`)**: http://localhost:5085
- **Support API (`Support.Api`)**: http://localhost:5080 (OpenAPI: `/openapi/v1.json`, Health: `/health`)
- **Notification Service (`Notification.Service`)**: http://localhost:5081 (SignalR Hub: `/hubs/support`, Recent: `/notifications/recent`, Health: `/health`)
- **Assignment Worker Health**: http://localhost:5082/health
- **RabbitMQ Management UI**: http://localhost:15672 (user/pass theo `.env`, mặc định `support_mq` / `support_mq_password_change_me`)

### Xem log có cấu trúc (JSON)
```powershell
docker compose logs -f support-api assignment-worker notification-service
```

### Dừng hệ thống
```powershell
docker compose down
```
(Thêm `-v` nếu muốn xóa luôn dữ liệu volume PostgreSQL & RabbitMQ: `docker compose down -v`.)

## 4. Danh sách API chính (`Support.Api`)

| Method | Endpoint | Mô tả |
| :--- | :--- | :--- |
| `POST` | `/tickets` | Tạo ticket mới (`Status = New`), lưu `TicketHistory`, publish `TicketCreatedEvent` vào RabbitMQ |
| `GET` | `/tickets` | Lấy danh sách ticket, hỗ trợ query `status`, `priority`, `search`, `page`, `pageSize` |
| `GET` | `/tickets/{id}` | Xem chi tiết ticket kèm toàn bộ `TicketHistory` |
| `PATCH` | `/tickets/{id}/status` | Cập nhật trạng thái theo luồng hợp lệ `New -> Assigned -> InProgress -> Resolved` |
| `GET` | `/users/{userId}/tickets` | Lấy danh sách ticket theo người gửi `userId` |
| `GET` | `/health` | Kiểm tra tình trạng kết nối PostgreSQL & RabbitMQ |

### Ví dụ gọi API bằng PowerShell

```powershell
# 1. Tạo ticket mới kèm X-Correlation-Id
$headers = @{ "X-Correlation-Id" = "demo-corr-001" }
$body = @{
  requesterId   = "alice"
  requesterName = "Nguyễn Alice"
  title         = "Không thể đăng nhập"
  description   = "Lỗi mật khẩu và xác thực 2FA"
  priority      = "High"
} | ConvertTo-Json

$ticket = Invoke-RestMethod -Uri "http://localhost:5080/tickets" -Method Post -Headers $headers -ContentType "application/json" -Body $body
$ticket

# 2. Xem chi tiết ticket (sau 2-3 giây Worker sẽ chuyển sang Assigned)
Invoke-RestMethod -Uri "http://localhost:5080/tickets/$($ticket.id)" -Method Get

# 3. Chuyển trạng thái Assigned -> InProgress
$patch = @{ status = "InProgress"; actor = "agent-sec-lead"; note = "Đang kiểm tra tài khoản" } | ConvertTo-Json
Invoke-RestMethod -Uri "http://localhost:5080/tickets/$($ticket.id)/status" -Method Patch -Headers $headers -ContentType "application/json" -Body $patch

# 4. Lấy danh sách ticket của alice
Invoke-RestMethod -Uri "http://localhost:5080/users/alice/tickets" -Method Get
```

## 5. Kịch bản kiểm thử tự động & chịu lỗi

### Chạy smoke test end-to-end
```powershell
.\scripts\smoke-test.ps1
```

### Kiểm thử chịu lỗi tạm thời (Fault-Tolerance)
Dừng `assignment-worker`, tạo ticket qua `Support.Api`, xác nhận ticket vẫn được lưu (`New`) và message nằm an toàn trong RabbitMQ, sau đó bật lại `assignment-worker` để xử lý bù:
```powershell
.\scripts\fault-tolerance-test.ps1
```

### Kiểm thử Retry + Dead-Letter Queue (DLQ)
Trên Web Dashboard bấm nút gợi ý **Test DLQ** (hoặc tạo ticket có tiêu đề chứa `[SIMULATE_POISON]`). `Assignment.Worker` sẽ thử lại 3 lần (mỗi lần cách nhau `RABBITMQ_RETRY_DELAY_MS` = 5000ms), sau đó đẩy message sang `ticket.assignment.dlq` trên RabbitMQ Management UI.

## 6. Build & Unit Test local (.NET 10 SDK)

```powershell
dotnet build SupportTicketSystem.sln
dotnet test SupportTicketSystem.sln
```
