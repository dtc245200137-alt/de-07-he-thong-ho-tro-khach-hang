let config = {
  apiBaseUrl: 'http://localhost:5080',
  signalRHubUrl: 'http://localhost:5081/hubs/support',
  notificationApiUrl: 'http://localhost:5081'
};

let connection = null;
let selectedTicketId = null;

const ALLOWED_TRANSITIONS = {
  New: ['Assigned'],
  Assigned: ['InProgress'],
  InProgress: ['Resolved'],
  Resolved: []
};

const PRESETS = {
  security: {
    title: 'Không thể đăng nhập bằng mật khẩu mới',
    description: 'Người dùng báo lỗi xác thực 2FA và tài khoản bị khóa sau 3 lần thử.',
    priority: 'High'
  },
  billing: {
    title: 'Lỗi thanh toán hóa đơn tháng 12',
    description: 'Khách hàng bị trừ tiền hai lần nhưng gói cước chưa được gia hạn.',
    priority: 'Medium'
  },
  incident: {
    title: 'Lỗi hệ thống 500 trên trang quản trị',
    description: 'API production đang timeout và mất kết nối database khẩn cấp.',
    priority: 'Critical'
  },
  poison: {
    title: '[SIMULATE_POISON] Test Retry & Dead-Letter Queue',
    description: 'Ticket mô phỏng lỗi xử lý trong Worker để kiểm chứng Retry + DLQ trên RabbitMQ.',
    priority: 'Low'
  }
};

const $ = (id) => document.getElementById(id);

function escapeHtml(str) {
  return String(str ?? '')
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#039;');
}

function formatTime(iso) {
  if (!iso) return '';
  return new Date(iso).toLocaleString('vi-VN');
}

function setSignalRBadge(state, text) {
  const el = $('signalrStatus');
  el.className = `status-pill status-${state}`;
  el.innerHTML = `<span class="dot"></span> ${escapeHtml(text)}`;
}

async function loadConfig() {
  try {
    const res = await fetch('/config.json');
    if (res.ok) {
      config = await res.json();
    }
  } catch (err) {
    console.warn('Could not load /config.json, using defaults.', err);
  }
}

async function connectSignalR() {
  if (connection) {
    try { await connection.stop(); } catch {}
    connection = null;
  }

  const userId = $('activeUserId').value.trim() || 'alice';
  const url = `${config.signalRHubUrl}?userId=${encodeURIComponent(userId)}`;

  connection = new signalR.HubConnectionBuilder()
    .withUrl(url)
    .withAutomaticReconnect([0, 2000, 5000, 10000])
    .build();

  connection.on('TicketEvent', async (evt) => {
    prependNotification(evt);
    await loadTickets();
    if (selectedTicketId && evt.ticketId === selectedTicketId) {
      await loadTicketDetail(selectedTicketId);
    }
  });

  connection.onreconnecting(() => setSignalRBadge('reconnecting', 'SignalR: Reconnecting...'));
  connection.onreconnected(() => setSignalRBadge('connected', `SignalR: Connected (${userId})`));
  connection.onclose(() => setSignalRBadge('disconnected', 'SignalR: Disconnected'));

  try {
    await connection.start();
    setSignalRBadge('connected', `SignalR: Connected (${userId})`);
    if (selectedTicketId) {
      await connection.invoke('JoinTicketGroup', selectedTicketId);
    }
  } catch (err) {
    console.error('SignalR connection failed:', err);
    setSignalRBadge('disconnected', 'SignalR: Unavailable');
  }
}

async function loadRecentNotifications() {
  try {
    const res = await fetch(`${config.notificationApiUrl}/notifications/recent?limit=20`);
    if (!res.ok) return;
    const list = await res.json();
    if (list.length > 0) {
      $('notificationFeed').innerHTML = '';
      list.reverse().forEach(prependNotification);
    }
  } catch {}
}

function prependNotification(evt) {
  const feed = $('notificationFeed');
  if (feed.querySelector('.empty')) {
    feed.innerHTML = '';
  }

  const li = document.createElement('li');
  const cls = evt.eventType === 'TicketAssigned'
    ? 'assigned'
    : evt.eventType === 'TicketStatusChanged' ? 'status' : '';
  li.className = `feed-item ${cls}`;
  li.innerHTML = `
    <div class="feed-title">
      <span>${escapeHtml(evt.eventType)}</span>
      <span class="badge badge-${escapeHtml(evt.status)}">${escapeHtml(evt.status)}</span>
    </div>
    <div>${escapeHtml(evt.message)}</div>
    <div class="feed-meta">
      User: ${escapeHtml(evt.requesterId)} • ${formatTime(evt.occurredAt)}<br/>
      CorrelationId: <code>${escapeHtml(evt.correlationId)}</code>
    </div>
  `;
  feed.prepend(li);

  while (feed.children.length > 50) {
    feed.lastElementChild.remove();
  }
}

async function loadTickets() {
  const params = new URLSearchParams();
  const status = $('statusFilter').value;
  const priority = $('priorityFilter').value;
  const search = $('searchInput').value.trim();

  if (status) params.set('status', status);
  if (priority) params.set('priority', priority);
  if (search) params.set('search', search);
  params.set('pageSize', '50');

  try {
    const res = await fetch(`${config.apiBaseUrl}/tickets?${params}`);
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    $('ticketCount').textContent = data.totalCount;
    renderTicketList(data.items);
  } catch (err) {
    $('ticketList').innerHTML = `<div class="empty">Không thể kết nối Support.Api (${escapeHtml(err.message)}).</div>`;
  }
}

function renderTicketList(items) {
  const container = $('ticketList');
  if (!items || items.length === 0) {
    container.innerHTML = '<div class="empty">Chưa có yêu cầu nào phù hợp bộ lọc.</div>';
    return;
  }

  container.innerHTML = items.map(t => `
    <div class="ticket-item ${t.id === selectedTicketId ? 'selected' : ''}" data-id="${escapeHtml(t.id)}">
      <div class="ticket-top">
        <div class="ticket-title">${escapeHtml(t.title)}</div>
        <span class="badge badge-${escapeHtml(t.status)}">${escapeHtml(t.status)}</span>
      </div>
      <div class="ticket-meta">
        <span>👤 ${escapeHtml(t.requesterName)} (${escapeHtml(t.requesterId)})</span>
        <span>🕒 ${formatTime(t.updatedAt)}</span>
      </div>
      <div class="badge-row">
        <span class="badge badge-${escapeHtml(t.priority)}">${escapeHtml(t.priority)}</span>
        ${t.assignedGroup ? `<span class="badge">Nhóm: ${escapeHtml(t.assignedGroup)}</span>` : '<span class="badge">Chờ phân công...</span>'}
        ${t.assignee ? `<span class="badge">Xử lý: ${escapeHtml(t.assignee)}</span>` : ''}
      </div>
    </div>
  `).join('');

  container.querySelectorAll('.ticket-item').forEach(el => {
    el.addEventListener('click', () => selectTicket(el.dataset.id));
  });
}

async function selectTicket(id) {
  if (selectedTicketId && connection?.state === signalR.HubConnectionState.Connected) {
    try { await connection.invoke('LeaveTicketGroup', selectedTicketId); } catch {}
  }

  selectedTicketId = id;
  if (connection?.state === signalR.HubConnectionState.Connected) {
    try { await connection.invoke('JoinTicketGroup', selectedTicketId); } catch {}
  }

  await loadTicketDetail(id);
  document.querySelectorAll('.ticket-item').forEach(el => {
    el.classList.toggle('selected', el.dataset.id === id);
  });
}

async function loadTicketDetail(id) {
  try {
    const res = await fetch(`${config.apiBaseUrl}/tickets/${encodeURIComponent(id)}`);
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const t = await res.json();

    $('ticketDetail').classList.remove('hidden');
    $('detailTitle').textContent = t.title;
    $('detailMeta').innerHTML = `ID: <code>${escapeHtml(t.id)}</code> • Người gửi: ${escapeHtml(t.requesterName)} (${escapeHtml(t.requesterId)}) • CorrelationId: <code>${escapeHtml(t.correlationId)}</code>`;
    $('detailDescription').textContent = t.description;
    $('detailBadges').innerHTML = `
      <span class="badge badge-${escapeHtml(t.status)}">${escapeHtml(t.status)}</span>
      <span class="badge badge-${escapeHtml(t.priority)}">${escapeHtml(t.priority)}</span>
      ${t.assignedGroup ? `<span class="badge">Nhóm: ${escapeHtml(t.assignedGroup)}</span>` : ''}
      ${t.assignee ? `<span class="badge">Nhân viên: ${escapeHtml(t.assignee)}</span>` : ''}
    `;

    const nextStatuses = ALLOWED_TRANSITIONS[t.status] || [];
    const btnContainer = $('transitionButtons');
    if (nextStatuses.length === 0) {
      btnContainer.innerHTML = '<span class="muted small">Ticket đã hoàn tất (Resolved).</span>';
    } else {
      btnContainer.innerHTML = nextStatuses.map(ns =>
        `<button class="btn btn-primary btn-sm" data-next="${ns}">Chuyển sang ${ns}</button>`
      ).join('');
      btnContainer.querySelectorAll('button').forEach(btn => {
        btn.addEventListener('click', () => updateTicketStatus(t.id, btn.dataset.next));
      });
    }

    $('detailHistory').innerHTML = (t.history || []).map(h => `
      <li>
        <strong>${escapeHtml(h.eventType)}</strong>
        (${h.fromStatus ? `${escapeHtml(h.fromStatus)} → ` : ''}${escapeHtml(h.ToStatus ?? h.toStatus)})
        — <span>${escapeHtml(h.actor)}</span>
        <div class="muted">${escapeHtml(h.note || '')}</div>
        <div class="feed-meta">${formatTime(h.occurredAt)} • Corr: <code>${escapeHtml(h.correlationId)}</code></div>
      </li>
    `).join('');
  } catch (err) {
    $('transitionFeedback').textContent = `Lỗi tải chi tiết: ${err.message}`;
    $('transitionFeedback').className = 'feedback err';
  }
}

async function updateTicketStatus(id, nextStatus) {
  const actor = $('transitionActor').value.trim() || 'support-agent';
  const note = $('transitionNote').value.trim();
  const feedback = $('transitionFeedback');

  try {
    const res = await fetch(`${config.apiBaseUrl}/tickets/${encodeURIComponent(id)}/status`, {
      method: 'PATCH',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ status: nextStatus, actor, note: note || null })
    });

    const data = await res.json();
    if (!res.ok) {
      throw new Error(data.error || `HTTP ${res.status}`);
    }

    $('transitionNote').value = '';
    feedback.textContent = `Đã chuyển trạng thái sang ${nextStatus}.`;
    feedback.className = 'feedback ok';
    await loadTickets();
    await loadTicketDetail(id);
  } catch (err) {
    feedback.textContent = `Không thể cập nhật: ${err.message}`;
    feedback.className = 'feedback err';
  }
}

async function createTicket(event) {
  event.preventDefault();
  const feedback = $('createFeedback');
  const payload = {
    requesterId: $('requesterId').value.trim(),
    requesterName: $('requesterName').value.trim(),
    title: $('title').value.trim(),
    description: $('description').value.trim(),
    priority: $('priority').value
  };

  try {
    const res = await fetch(`${config.apiBaseUrl}/tickets`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    });

    const data = await res.json();
    if (!res.ok) {
      throw new Error(data.error || `HTTP ${res.status}`);
    }

    const corrId = res.headers.get('X-Correlation-Id') || data.correlationId;
    feedback.textContent = `Đã tạo ticket! CorrelationId: ${corrId}`;
    feedback.className = 'feedback ok';
    $('title').value = '';
    $('description').value = '';
    await loadTickets();
    await selectTicket(data.id);
  } catch (err) {
    feedback.textContent = `Lỗi tạo ticket: ${err.message}`;
    feedback.className = 'feedback err';
  }
}

document.addEventListener('DOMContentLoaded', async () => {
  await loadConfig();

  $('createTicketForm').addEventListener('submit', createTicket);
  $('refreshBtn').addEventListener('click', loadTickets);
  $('statusFilter').addEventListener('change', loadTickets);
  $('priorityFilter').addEventListener('change', loadTickets);
  $('searchInput').addEventListener('input', () => {
    clearTimeout(window._searchTimer);
    window._searchTimer = setTimeout(loadTickets, 250);
  });
  $('reconnectBtn').addEventListener('click', connectSignalR);
  $('closeDetailBtn').addEventListener('click', () => {
    selectedTicketId = null;
    $('ticketDetail').classList.add('hidden');
  });
  $('clearFeedBtn').addEventListener('click', () => {
    $('notificationFeed').innerHTML = '<li class="empty">Chưa có sự kiện mới...</li>';
  });

  document.querySelectorAll('[data-preset]').forEach(btn => {
    btn.addEventListener('click', () => {
      const p = PRESETS[btn.dataset.preset];
      if (!p) return;
      $('title').value = p.title;
      $('description').value = p.description;
      $('priority').value = p.priority;
    });
  });

  await Promise.all([loadTickets(), loadRecentNotifications()]);
  await connectSignalR();
});
