# BÁO CÁO BÀI TẬP LỚN
## Học phần: Phát triển ứng dụng phân tán
## Đề tài 07: Hệ thống hỗ trợ yêu cầu khách hàng (Customer Support Ticket System)

---

## 1. Mô tả bài toán & Mục tiêu

Trong các hệ thống chăm sóc khách hàng hiện đại, lượng yêu cầu hỗ trợ (ticket) gửi đến liên tục cần được tiếp nhận nhanh chóng, phân loại tự động đến đúng nhóm/nhân viên xử lý và thông báo trạng thái tức thời cho người dùng. Nếu xử lý đồng bộ toàn bộ quy trình (lưu DB → chạy luật phân công → gửi thông báo realtime) trong một HTTP request, hệ thống sẽ bị nghẽn cổ chai và dễ mất khả năng phục vụ khi một thành phần gặp sự cố tạm thời.

**Mục tiêu đề tài:**
- Xây dựng hệ thống phân tán tách biệt thành các dịch vụ độc lập trên nền tảng **.NET 10**, triển khai trọn gói bằng **Docker Compose**.
- Tách rời (decouple) bước tiếp nhận yêu cầu (`Support.Api`) và bước phân công (`Assignment.Worker`) thông qua message broker **RabbitMQ**.
- Thông báo trạng thái theo thời gian thực tới người dùng thông qua **SignalR** (`Notification.Service`).
- Đảm bảo tính nhất quán lịch sử (`TicketHistory`), chống xử lý trùng (`ProcessedEvents`), theo vết luồng phân tán (`CorrelationId`), Retry/Dead-Letter Queue (DLQ) và khả năng chịu lỗi tạm thời.

---

## 2. Phân tích yêu cầu

### 2.1. Yêu cầu chức năng
1. Tạo yêu cầu hỗ trợ mới (`POST /tickets`) với trạng thái khởi tạo `New`.
2. Tra cứu danh sách có lọc theo trạng thái, mức ưu tiên, từ khóa, phân trang (`GET /tickets`).
3. Tra cứu chi tiết yêu cầu kèm lịch sử thay đổi (`GET /tickets/{id}`).
4. Tra cứu danh sách yêu cầu theo người gửi (`GET /users/{userId}/tickets`).
5. Đưa yêu cầu mới vào queue RabbitMQ để `Assignment.Worker` phân loại và gán nhóm/nhân viên xử lý.
6. Cập nhật trạng thái tuân thủ state machine `New -> Assigned -> InProgress -> Resolved` (`PATCH /tickets/{id}/status`).
7. Phát sự kiện miền (domain events) khi ticket được tạo, phân công hoặc đổi trạng thái.
8. Đẩy thông báo realtime qua SignalR tới đúng `userId` và group ticket liên quan.
9. Lưu đầy đủ lịch sử thay đổi trong bảng `TicketHistory`.

### 2.2. Yêu cầu phi chức năng & Mở rộng
- **Containerization:** Mỗi service .NET có `Dockerfile` riêng, giao tiếp qua Docker network (`support-net`) bằng service name.
- **Configuration externalization:** Toàn bộ connection string, RabbitMQ credentials, URL và port được cấu hình qua biến môi trường / `.env`.
- **Resilience:** Retry có độ trễ + Dead-Letter Queue (DLQ), Idempotent consumer, Health checks (`/health`), Structured logging (JSON), Correlation ID xuyên suốt.
- **Fault Tolerance:** Khi `Assignment.Worker` hoặc `Notification.Service` tạm dừng, `Support.Api` vẫn tiếp nhận request bình thường; message được giữ bền vững (persistent) trong RabbitMQ và tự động xử lý bù khi service khởi động lại.

---

## 3. Kiến trúc hệ thống

### 3.1. Sơ đồ kiến trúc tổng quan

```mermaid
flowchart TB
    User["Client.Web (SPA + SignalR)\nPort 5085"] -->|REST + X-Correlation-Id| Api["Support.Api (Minimal API)\nPort 5080"]
    Api -->|EF Core| Pg[("PostgreSQL 16\nPort 5432")]
    Api -->|Publish Events| Broker["RabbitMQ 3.13\nsupport.events (Topic Exchange)"]

    subgraph Consumers["Async Consumers"]
        Worker["Assignment.Worker\nPort 5082"]
        Notif["Notification.Service (SignalR Hub)\nPort 5081"]
    end

    Broker -->|ticket.created| Worker
    Worker -->|Update Ticket + History + ProcessedEvents| Pg
    Worker -->|Publish ticket.assigned| Broker

    Broker -->|ticket.*| Notif
    Notif -->|WebSocket / SignalR| User
```

### 3.2. Thiết kế các thành phần

| Thành phần | Công nghệ | Trách nhiệm chính |
| :--- | :--- | :--- |
| `Shared.Contracts` | .NET 10 Class Library | Định nghĩa Enums, DTOs, Domain Events, `TicketRules`, `RabbitMqTopology` và helper headers. |
| `Support.Infrastructure` | EF Core 10 + Npgsql | Quản lý schema PostgreSQL: `Tickets`, `TicketHistory`, `ProcessedEvents`. |
| `Support.Api` | ASP.NET Core Minimal API | Expose REST API, validate state machine, gắn `X-Correlation-Id`, publish event bền vững vào RabbitMQ. |
| `Assignment.Worker` | BackgroundService + HTTP `/health` | Consume `ticket.created`, kiểm tra idempotency trên DB, chạy `AssignmentRuleEngine`, cập nhật DB và phát `TicketAssignedEvent`. |
| `Notification.Service` | ASP.NET Core + SignalR | Consume `ticket.*`, khử trùng sự kiện, lưu buffer sự kiện gần nhất và đẩy realtime tới `user:{userId}`, `ticket:{id}`, `all-tickets`. |
| `Client.Web` | ASP.NET Core Static + SPA JS | Giao diện quản trị trực quan, đọc cấu hình động qua `/config.json`, minh họa end-to-end. |

---

## 4. Cơ chế giao tiếp phân tán & Luồng xử lý

### 4.1. Sequence Diagram — Luồng tạo & phân công ticket

```mermaid
sequenceDiagram
    autonumber
    actor C as Client.Web
    participant A as Support.Api
    participant D as PostgreSQL
    participant Q as RabbitMQ
    participant W as Assignment.Worker
    participant N as Notification.Service

    C->>A: POST /tickets (X-Correlation-Id)
    A->>D: INSERT Tickets (New) + TicketHistory
    A->>Q: Publish ticket.created (persistent + correlation header)
    A-->>C: 201 Created (X-Correlation-Id)

    par Broadcast tạo mới
        Q->>N: Deliver ticket.created
        N-->>C: SignalR TicketEvent (TicketCreated)
    and Phân công tự động
        Q->>W: Deliver ticket.created
        W->>D: Check ProcessedEvents (idempotency)
        W->>W: AssignmentRuleEngine.Evaluate()
        W->>D: UPDATE Ticket (Assigned) + INSERT History + ProcessedEvents
        W->>Q: Publish ticket.assigned
        Q->>N: Deliver ticket.assigned
        N-->>C: SignalR TicketEvent (TicketAssigned)
    end
```

### 4.2. Thiết kế RabbitMQ Topology (Retry & Dead-Letter Queue)
- **Main Exchange:** `support.events` (`topic`, durable).
- **Retry Exchange:** `support.retry` (`direct`, durable) đẩy vào retry queue có `x-message-ttl` = `5000ms` và dead-letter quay về riêng từng queue thông qua routing key riêng (`ticket.assignment.requeue` / `ticket.notification.requeue`). Cách thiết kế này đảm bảo khi `Assignment.Worker` retry thì không vô tình phát lại message sang `Notification.Service`.
- **Dead-Letter Exchange:** `support.dlx` (`direct`, durable) lưu message lỗi vĩnh viễn vào `ticket.assignment.dlq` và `ticket.notification.dlq` kèm header `x-last-error` và `x-failed-at`.

### 4.3. Rule Engine phân công tự động (`Assignment.Worker`)
1. `Critical` hoặc từ khóa sự cố (`outage`, `down`, `500`, `sập`, `lỗi hệ thống`...) → **SRE / Incident** (`agent-sre-lead` / `agent-sre-01`).
2. Từ khóa bảo mật/đăng nhập (`password`, `login`, `2fa`, `mật khẩu`, `đăng nhập`...) → **Security & Auth** (`agent-sec-lead` / `agent-sec-01`).
3. Từ khóa thanh toán (`billing`, `payment`, `invoice`, `thanh toán`, `hóa đơn`...) → **Billing Support** (`agent-billing-lead` / `agent-billing-01`).
4. Ưu tiên `High` còn lại → **Tier-2 Escalation** (`agent-t2-01`).
5. Mặc định → **General Support** (`agent-gen-01`).

---

## 5. Thiết kế cơ sở dữ liệu (PostgreSQL)

- **`Tickets`**: lưu thông tin ticket (`Id`, `RequesterId`, `RequesterName`, `Title`, `Description`, `Priority`, `Status`, `AssignedGroup`, `Assignee`, `CorrelationId`, `CreatedAt`, `UpdatedAt`).
- **`TicketHistory`**: lưu lịch sử thay đổi trạng thái và người xử lý (`Id`, `TicketId`, `EventType`, `FromStatus`, `ToStatus`, `AssignedGroup`, `Assignee`, `Actor`, `Note`, `CorrelationId`, `OccurredAt`).
- **`ProcessedEvents`**: lưu khóa kép `(EventId, ConsumerName)` phục vụ idempotency khi consumer nhận lại message trùng lặp.

Script DDL đầy đủ nằm tại `db/init.sql` và đồng bộ hoàn toàn với EF Core `SupportDbContext`.

---

## 6. Triển khai & Kiểm thử

### 6.1. Triển khai bằng Docker Compose
```powershell
Copy-Item .env.example .env
docker compose up --build -d
docker compose ps
```

### 6.2. Kịch bản kiểm thử đã thực hiện
1. **Unit tests (`xUnit`)**: Kiểm tra state machine chuyển trạng thái (`TicketStatusRulesTests`) và rule engine phân loại (`AssignmentRuleEngineTests`).
2. **Smoke test (`scripts/smoke-test.ps1`)**: Kiểm tra health check, tạo ticket kèm `X-Correlation-Id`, chờ Worker gán nhóm (`Assigned`), chuyển trạng thái `InProgress -> Resolved`, đối chiếu `TicketHistory`, `/users/{userId}/tickets` và `/notifications/recent`.
3. **Fault-tolerance test (`scripts/fault-tolerance-test.ps1`)**: Dừng `assignment-worker`, tạo ticket mới (vẫn trả về `201 Created`, trạng thái `New`), bật lại `assignment-worker` và xác nhận ticket tự động chuyển sang `Assigned`.
4. **Retry & DLQ test**: Tạo ticket có tiền tố `[SIMULATE_POISON]`, quan sát log retry 3 lần trong `assignment-worker` và kiểm tra message xuất hiện trong `ticket.assignment.dlq` trên RabbitMQ Management UI.

---

## 7. Đánh giá & Hướng phát triển

### Ưu điểm
- Các service độc lập, giao tiếp bất đồng bộ rõ ràng, dễ mở rộng theo chiều ngang (nhiều instance `Assignment.Worker` cùng consume `ticket.assignment.queue`).
- Đáp ứng đầy đủ các cơ chế chuẩn của hệ thống phân tán: Idempotency, Correlation ID, Retry/DLQ, Structured Logging, Health Check và phục hồi sau sự cố.
- Triển khai 1 lệnh bằng Docker Compose, giao diện web demo trực quan.

### Hướng mở rộng
- Áp dụng **Transactional Outbox Pattern** trong `Support.Api` để đảm bảo tính nguyên tử giữa lưu DB và publish RabbitMQ ngay cả khi RabbitMQ tạm ngừng hoạt động đúng thời điểm `POST /tickets`.
- Tích hợp **OpenTelemetry + Jaeger/Grafana Loki** để trực quan hóa distributed trace theo `CorrelationId`.
- Bổ sung **JWT Authentication / RBAC** phân quyền khách hàng và nhân viên hỗ trợ.
- Sử dụng **Redis Backplane** cho SignalR khi scale ngang nhiều instance `Notification.Service`.
