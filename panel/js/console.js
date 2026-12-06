/* ============================================================
   帆船控制台 · 控制台扩展
   - 侧栏 / 顶栏线性图标
   - 多主题（经典浅色 / 石墨深色 / 午夜蓝 / 护眼米色 / 跟随系统）
   - 日志中心：玩家进出 / 房间记录 / 聊天记录（logs/类别/日期.jsonl）
   - 聊天中心的聊天记录查看器（按房间、按日期）
   - 数据大屏的系统监控
   - QQ 消息模板编辑器（Markdown 工具栏 + 占位符 + 实时预览）
   ============================================================ */
(function () {
  'use strict';

  // ---------------------------------------------------------------- icons
  var P = {
    dashboard: '<rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/>',
    games: '<rect x="2" y="6" width="20" height="12" rx="3"/><path d="M6 12h4M8 10v4"/><circle cx="16" cy="11" r="1"/><circle cx="18" cy="13" r="1"/>',
    players: '<circle cx="12" cy="8" r="4"/><path d="M4 21c0-4 4-6 8-6s8 2 8 6"/>',
    chat: '<path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z"/>',
    reconnect: '<path d="M9 7V3M15 7V3M7 7h10v4a5 5 0 0 1-10 0z"/><path d="M12 16v5"/>',
    eventlogs: '<path d="M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><path d="M14 3v6h6M8 13h8M8 17h5"/>',
    behaviors: '<path d="M3 12h4l3-8 4 16 3-8h4"/>',
    reports: '<path d="M4 21V4h11l-1 4h6v9h-9l1-4H4"/>',
    replays: '<circle cx="12" cy="12" r="9"/><path d="M10 8l6 4-6 4z"/>',
    stats: '<path d="M4 20V10M10 20V4M16 20v-7M22 20H2"/>',
    times: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 3"/>',
    footprints: '<path d="M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z"/><circle cx="12" cy="10" r="2.5"/>',
    bans: '<circle cx="12" cy="12" r="9"/><path d="M5.6 5.6l12.8 12.8"/>',
    schedule: '<rect x="3" y="4" width="18" height="17" rx="2"/><path d="M3 9h18M8 2v4M16 2v4M8 14h3"/>',
    welcome: '<path d="M4 4h16v12H8l-4 4z"/><path d="M8 9h8M8 12h5"/>',
    broadcast: '<path d="M3 10v4h4l6 4V6L7 10z"/><path d="M17 8a5 5 0 0 1 0 8"/>',
    filter: '<path d="M3 4h18l-7 9v6l-4 2v-8z"/>',
    titles: '<circle cx="12" cy="9" r="6"/><path d="M8.5 14L7 22l5-3 5 3-1.5-8"/>',
    codes: '<rect x="3" y="11" width="18" height="10" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>',
    ai: '<rect x="4" y="7" width="16" height="13" rx="3"/><path d="M12 3v4M9 13h.01M15 13h.01M9 17h6"/>',
    aichats: '<path d="M4 5h16v11H9l-5 4z"/><path d="M8 9h8M8 12h6"/>',
    aisettings: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z"/>',
    settings: '<circle cx="12" cy="8" r="4"/><path d="M4 21c0-4 4-6 8-6"/><path d="M17 15l1.5 1.5L22 13"/>',
    server: '<rect x="3" y="4" width="18" height="7" rx="1.5"/><rect x="3" y="13" width="18" height="7" rx="1.5"/><path d="M7 7.5h.01M7 16.5h.01"/>',
    logs: '<path d="M9 5h11M9 12h11M9 19h11M4 5h.01M4 12h.01M4 19h.01"/>',
    search: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-4-4"/>',
    palette: '<circle cx="12" cy="12" r="9"/><circle cx="8" cy="10" r="1.2"/><circle cx="12" cy="7.5" r="1.2"/><circle cx="16" cy="10" r="1.2"/><path d="M12 21a2.5 2.5 0 0 1 0-5h2a3 3 0 0 0 3-3"/>',
    logo: '<path d="M12 3v15M5 13l7 5 7-5M3 21h18M12 3l6 9H12"/>',
    kpiGames: '<rect x="2" y="6" width="20" height="12" rx="3"/><path d="M6 12h4M8 10v4"/>',
    kpiPlayers: '<circle cx="9" cy="8" r="3.5"/><path d="M2 20c0-3.5 3-5.5 7-5.5s7 2 7 5.5M16 4a3.5 3.5 0 0 1 0 7M22 20c0-3-2-4.8-5-5.3"/>',
    kpiJoin: '<path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4M10 17l5-5-5-5M15 12H3"/>',
    kpiChat: '<path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z"/>',
    kpiReport: '<path d="M4 21V4h11l-1 4h6v9h-9l1-4H4"/>',
    kpiKill: '<path d="M14.5 4l5.5 5.5L9 20.5 3.5 15z"/><path d="M12 7l5 5"/>',
  };
  function svg(name, size) {
    return '<svg class="ico" width="' + (size || 16) + '" height="' + (size || 16) + '" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + (P[name] || '') + '</svg>';
  }
  window.consoleIcon = svg;

  function applyIcons() {
    document.querySelectorAll('.sidebar .tab').forEach(function (tab) {
      var ico = tab.querySelector('.tab-ico');
      if (ico && P[tab.dataset.tab]) ico.innerHTML = svg(tab.dataset.tab, 16);
    });
    var logo = document.querySelector('.brand .logo'); if (logo) logo.innerHTML = svg('logo', 16);
    var tb = document.getElementById('themeBtn'); if (tb) tb.innerHTML = svg('palette', 16);
    var gs = document.querySelector('.gs-glass'); if (gs) gs.innerHTML = svg('search', 14);
    var kpis = ['kpiGames', 'kpiPlayers', 'kpiJoin', 'kpiChat', 'kpiReport', 'kpiKill'];
    document.querySelectorAll('#tab-dashboard .kpi-ico').forEach(function (el, i) { if (kpis[i]) el.innerHTML = svg(kpis[i], 16); });
  }

  // ---------------------------------------------------------------- themes
  var THEMES = ['light', 'dark', 'midnight', 'paper', 'system'];
  var mq = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;
  function resolveTheme(mode) {
    if (mode === 'system') return mq && mq.matches ? 'dark' : 'light';
    return THEMES.indexOf(mode) >= 0 ? mode : 'light';
  }
  function currentMode() {
    var m = null;
    try { m = localStorage.getItem('webpanel_theme'); } catch (e) { }
    return THEMES.indexOf(m) >= 0 ? m : 'light';
  }
  window.setColorMode = function (mode) {
    if (THEMES.indexOf(mode) < 0) mode = 'light';
    try { localStorage.setItem('webpanel_theme', mode); } catch (e) { }
    document.documentElement.setAttribute('data-theme', resolveTheme(mode));
    window.syncModeRow();
  };
  window.syncModeRow = function () {
    var cur = currentMode();
    document.querySelectorAll('#modeRow [data-mode]').forEach(function (b) { b.classList.toggle('active', b.dataset.mode === cur); });
  };
  window.toggleTheme = function () {
    var cur = resolveTheme(currentMode());
    window.setColorMode(cur === 'light' || cur === 'paper' ? 'dark' : 'light');
  };
  if (mq && mq.addEventListener) mq.addEventListener('change', function () { if (currentMode() === 'system') window.setColorMode('system'); });
  document.documentElement.setAttribute('data-theme', resolveTheme(currentMode()));

  // ---------------------------------------------------------------- helpers
  function h(s) { return (typeof esc === 'function') ? esc(s == null ? '' : String(s)) : String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function el(id) { return document.getElementById(id); }
  function todayStr() { var d = new Date(); return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0'); }
  function tm(iso, withDate) {
    if (!iso) return '-';
    var d = new Date(iso); if (isNaN(d)) return h(iso);
    var p = function (n) { return String(n).padStart(2, '0'); };
    var t = p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds());
    return withDate ? (d.getMonth() + 1) + '-' + p(d.getDate()) + ' ' + t : t;
  }
  function dur(sec) {
    if (sec == null) return '-';
    sec = Math.max(0, Math.round(sec));
    var d = Math.floor(sec / 86400), hh = Math.floor(sec % 86400 / 3600), m = Math.floor(sec % 3600 / 60), s = sec % 60;
    if (d) return d + '天' + hh + '小时';
    if (hh) return hh + '小时' + m + '分';
    if (m) return m + '分' + s + '秒';
    return s + '秒';
  }
  function bytes(n) {
    if (n == null || isNaN(n)) return '-';
    var u = ['B', 'KB', 'MB', 'GB', 'TB']; var i = 0; n = Number(n);
    while (n >= 1024 && i < u.length - 1) { n /= 1024; i++; }
    return (n >= 100 || i === 0 ? n.toFixed(0) : n.toFixed(1)) + ' ' + u[i];
  }
  function baseUrl() {
    if (typeof isEmbedded !== 'undefined' && isEmbedded) return '/webadmin';
    return (state.server || '').replace(/\/+$/, '') + '/webadmin';
  }

  // ---------------------------------------------------------------- labels
  var PLAYER_FIELDS = [['name', '游戏内名字'], ['clientName', '连接名'], ['clientId', '客户端 ID'], ['friendCode', '好友码'], ['puid', 'PUID'], ['fid', 'FID'],
    ['ip', 'IP'], ['serverPort', '连接端口（服务器）'], ['deltaPort', '专属端口'], ['port', '玩家源端口'], ['platform', '平台'], ['platformName', '平台名称'], ['gameVersion', '游戏版本'], ['language', '语言'],
    ['chatMode', '聊天模式'], ['isHost', '房主'], ['limbo', '状态'], ['connected', '连接中'], ['pingMs', '延迟 (ms)'], ['mods', '模组'],
    ['color', '颜色'], ['hat', '帽子'], ['skin', '皮肤'], ['visor', '面饰'], ['pet', '宠物'], ['namePlate', '名牌'], ['level', '等级'],
    ['role', '身份'], ['isImpostor', '内鬼'], ['isDead', '已死亡'], ['tasks', '任务数'], ['tasksDone', '已完成任务']];
  var ROOM_FIELDS = [['code', '房间码'], ['displayName', '显示名'], ['state', '状态'], ['isPublic', '公开'], ['playerCount', '人数'], ['maxPlayers', '最大人数'],
    ['map', '地图'], ['impostors', '内鬼数'], ['gameMode', '模式'], ['language', '语言'], ['hostName', '房主'], ['hostFriendCode', '房主好友码'],
    ['hostClientId', '房主客户端 ID'], ['hostAuthority', '房主权威（模组）'], ['modGuid', '模组 GUID']];
  var EVENTS = {
    players: [['', '全部事件'], ['join', '加入'], ['leave', '离开'], ['refused', '拒绝进入']],
    rooms: [['', '全部事件'], ['created', '创建'], ['started', '开局'], ['ended', '结束'], ['closed', '关闭']],
    chat: [['', '全部类型'], ['player', '玩家'], ['command', '命令'], ['blocked', '违禁词拦截'], ['intercepted', '已拦截'], ['report_input', '举报输入'], ['server', '服务器公告'], ['panel_public', '面板公开'], ['panel_private', '面板私信']],
  };
  var EVENT_BADGE = { join: 'green', leave: 'gray', refused: 'red', created: 'blue', started: 'green', ended: 'purple', closed: 'gray',
    player: 'blue', command: 'purple', blocked: 'red', intercepted: 'orange', report_input: 'orange', server: 'yellow', panel_public: 'green', panel_private: 'purple' };
  function evLabel(kind, ev) { var list = EVENTS[kind] || []; for (var i = 0; i < list.length; i++) if (list[i][0] === ev) return list[i][1]; return ev || '-'; }
  function evBadge(kind, ev) { return '<span class="badge badge-' + (EVENT_BADGE[ev] || 'gray') + '">' + h(evLabel(kind, ev)) + '</span>'; }
  function fmtVal(v) {
    if (v === true) return '是'; if (v === false) return '否';
    if (v == null || v === '') return '<span class="muted">-</span>';
    if (Array.isArray(v)) return v.length ? v.map(h).join('<br>') : '<span class="muted">-</span>';
    return h(v);
  }
  function kvTable(obj, fields) {
    if (!obj) return '<div class="muted">无</div>';
    var known = {}; var rows = fields.map(function (f) { known[f[0]] = 1; return '<tr><th>' + h(f[1]) + '</th><td>' + fmtVal(obj[f[0]]) + '</td></tr>'; });
    Object.keys(obj).forEach(function (k) { if (!known[k] && k !== 'players') rows.push('<tr><th>' + h(k) + '</th><td>' + fmtVal(obj[k]) + '</td></tr>'); });
    return '<table class="kv-table">' + rows.join('') + '</table>';
  }
  function playerCell(p) {
    if (!p) return '<span class="muted">-</span>';
    return '<strong>' + h(p.name || p.clientName || '?') + '</strong>' + (p.isHost ? ' <span class="badge badge-yellow">房主</span>' : '');
  }

  // ---------------------------------------------------------------- 日志中心
  var el_state = { kind: 'players', records: [], timer: null };
  window.elSwitch = function (kind) {
    el_state.kind = kind;
    document.querySelectorAll('#elSeg .seg-btn').forEach(function (b) { b.classList.toggle('active', b.dataset.kind === kind); });
    var isConsole = kind === 'console';
    el('elTitle').textContent = { players: '玩家进出', rooms: '房间记录', chat: '聊天记录', console: '终端输出' }[kind];
    if (!isConsole) el('elEvent').innerHTML = EVENTS[kind].map(function (e) { return '<option value="' + e[0] + '">' + h(e[1]) + '</option>'; }).join('');
    el('elTextGroup').style.display = (kind === 'chat' || isConsole) ? '' : 'none';
    ['elEventGroup', 'elRoomGroup', 'elPlayerGroup'].forEach(function (id) { el(id).style.display = isConsole ? 'none' : ''; });
    el('elConsole').style.display = isConsole ? '' : 'none';
    el('elTableWrap').style.display = isConsole ? 'none' : '';
    el('elDownloadBtn').textContent = isConsole ? '下载 LOG' : '下载 JSONL';
    elLoadDates().then(function () { window.elLoad(); });
  };
  function elLoadDates() {
    var url = el_state.kind === 'console' ? '/api/consolelogs/dates' : '/api/eventlogs/dates?kind=' + el_state.kind;
    return api('GET', url).then(function (d) {
      var sel = el('elDate'); var prev = sel.value;
      var dates = (d && d.dates) || []; var today = (d && d.today) || todayStr();
      if (dates.indexOf(today) < 0) dates.unshift(today);
      sel.innerHTML = dates.map(function (x) { return '<option value="' + x + '">' + x + (x === today ? '（今天）' : '') + '</option>'; }).join('');
      if (prev && dates.indexOf(prev) >= 0) sel.value = prev;
      el('elFile').textContent = 'logs/' + el_state.kind + '/' + sel.value + (el_state.kind === 'console' ? '.log' : '.jsonl');
    });
  }
  window.elLoad = async function () {
    var kind = el_state.kind;
    if (kind === 'console') { return elLoadConsole(); }
    el('elFile').textContent = 'logs/' + kind + '/' + (el('elDate').value || todayStr()) + '.jsonl';
    var body = { kind: kind, date: el('elDate').value, event: el('elEvent').value, room: el('elRoom').value.trim().toUpperCase(),
      player: el('elPlayer').value.trim(), text: kind === 'chat' ? el('elText').value.trim() : '', limit: parseInt(el('elLimit').value, 10) || 200 };
    var d = await api('POST', '/api/eventlogs/query', body);
    if (!d || !d.success) { el('elBody').innerHTML = '<tr><td><div class="empty-state"><p>' + h((d && d.message) || '加载失败') + '</p></div></td></tr>'; return; }
    el_state.records = d.records || [];
    renderEl();
  };
  async function elLoadConsole() {
    var date = el('elDate').value || todayStr();
    el('elFile').textContent = 'logs/console/' + date + '.log';
    var limit = Math.max(parseInt(el('elLimit').value, 10) || 200, 200) * 2;
    var q = '/api/consolelogs/tail?date=' + encodeURIComponent(date) + '&lines=' + limit + '&search=' + encodeURIComponent(el('elText').value.trim());
    var d = await api('GET', q);
    var box = el('elConsole');
    if (!d || !d.success) { box.textContent = (d && d.message) || '加载失败'; return; }
    var nearBottom = box.scrollHeight - box.scrollTop - box.clientHeight < 40;
    box.textContent = (d.lines && d.lines.length) ? d.lines.join('\n') : '这一天没有终端输出（升级到本版本之后才开始记录）';
    if (nearBottom || !box.dataset.loaded) box.scrollTop = box.scrollHeight;
    box.dataset.loaded = '1';
  }
  function renderEl() {
    var kind = el_state.kind, recs = el_state.records;
    var heads = {
      players: ['时间', '事件', '玩家', '好友码', 'IP', '平台 / 版本', '房间', '原因 / 在房时长'],
      rooms: ['时间', '事件', '房间', '房主', '人数', '地图 / 模式', '结果', '时长'],
      chat: ['时间', '类型', '房间', '发送者', '好友码', '内容'],
    }[kind];
    el('elHead').innerHTML = '<tr>' + heads.map(function (x) { return '<th>' + x + '</th>'; }).join('') + '</tr>';
    if (!recs.length) { el('elBody').innerHTML = '<tr><td colspan="' + heads.length + '"><div class="empty-state"><p>没有符合条件的记录</p></div></td></tr>'; return; }
    el('elBody').innerHTML = recs.map(function (r, i) {
      var room = r.room || {}, p = r.player;
      var cells;
      if (kind === 'players') {
        var extra = r.reasonText ? h(r.reasonText) : '';
        if (r.sessionSeconds != null) extra += (extra ? ' · ' : '') + '在房 ' + dur(r.sessionSeconds);
        cells = [tm(r.time), evBadge(kind, r.event), playerCell(p), h(p && p.friendCode || '-'), '<span class="mono">' + h(p && p.ip || '-') + '</span>',
          h((p && p.platform || '-') + ' / ' + (p && p.gameVersion || '-')), '<span class="mono">' + h(room.code || '-') + '</span>', extra || '<span class="muted">-</span>'];
      } else if (kind === 'rooms') {
        cells = [tm(r.time), evBadge(kind, r.event), '<span class="mono">' + h(room.code || '-') + '</span>' + (room.modGuid ? ' <span class="badge badge-purple">模组</span>' : ''),
          h(room.hostName || '-'), h((room.players ? room.players.length : room.playerCount) + ' / ' + (room.maxPlayers || '-')),
          h((room.map || '-') + ' / ' + (room.gameMode || '-')), h(r.reasonText || '-'), dur(r.durationSeconds)];
      } else {
        var sender = p ? playerCell(p) : '<strong>' + h(r.senderName || '-') + '</strong>';
        var msg = h(r.message || '');
        if (r.targets && r.targets.length) msg = '<span class="muted">→ ' + h(r.targets.map(function (t) { return t.name; }).join('、')) + '</span> ' + msg;
        if (r.detail) msg += ' <span class="muted">（' + h(r.detail) + '）</span>';
        cells = [tm(r.time), evBadge(kind, r.kind), '<span class="mono">' + h(room.code || '-') + '</span>', sender, h(p && p.friendCode || '-'), '<div class="cell-wrap">' + msg + '</div>'];
      }
      return '<tr class="clickable" onclick="elDetail(' + i + ')">' + cells.map(function (c) { return '<td>' + c + '</td>'; }).join('') + '</tr>';
    }).join('');
  }
  window.elDetail = function (i) {
    var r = el_state.records[i]; if (!r) return;
    var kind = el_state.kind;
    var sum = [['时间', new Date(r.time).toLocaleString()], ['事件', evLabel(kind, r.event || r.kind)]];
    if (r.reasonText) sum.push(['原因', r.reasonText]);
    if (r.reason) sum.push(['原因代码', r.reason]);
    if (r.joinedAt) sum.push(['加入时间', new Date(r.joinedAt).toLocaleString()]);
    if (r.sessionSeconds != null) sum.push(['在房时长', dur(r.sessionSeconds)]);
    if (r.durationSeconds != null) sum.push([r.event === 'closed' ? '房间存在时长' : '对局时长', dur(r.durationSeconds)]);
    if (r.winner) sum.push(['获胜方', r.winner === 'crewmates' ? '船员' : '内鬼']);
    if (kind === 'chat') { sum.push(['发送者', r.senderName]); sum.push(['内容', r.message]); if (r.detail) sum.push(['说明', r.detail]); sum.push(['被拦截', r.cancelled ? '是' : '否']); }
    var html = '<div class="detail-sec"><div class="sub-title">概要</div><table class="kv-table">' + sum.map(function (x) { return '<tr><th>' + h(x[0]) + '</th><td>' + h(x[1]) + '</td></tr>'; }).join('') + '</table></div>';
    if (r.player) html += '<div class="detail-sec"><div class="sub-title">玩家信息</div>' + kvTable(r.player, PLAYER_FIELDS) + '</div>';
    if (r.targets && r.targets.length) r.targets.forEach(function (t, k) { html += '<div class="detail-sec"><div class="sub-title">接收者 ' + (k + 1) + '</div>' + kvTable(t, PLAYER_FIELDS) + '</div>'; });
    if (r.room) html += '<div class="detail-sec"><div class="sub-title">房间信息</div>' + kvTable(r.room, ROOM_FIELDS) + '</div>';
    if (r.room && r.room.players && r.room.players.length) {
      html += '<div class="detail-sec"><div class="sub-title">房间内玩家（' + r.room.players.length + '）</div><div class="table-wrap"><table class="compact"><thead><tr><th>名字</th><th>好友码</th><th>IP</th><th>平台</th><th>颜色</th><th>身份</th><th>状态</th><th>任务</th></tr></thead><tbody>' +
        r.room.players.map(function (p) {
          return '<tr><td>' + playerCell(p) + '</td><td>' + h(p.friendCode || '-') + '</td><td class="mono">' + h(p.ip || '-') + '</td><td>' + h(p.platform || '-') + '</td><td>' + h(p.color || '-') + '</td><td>' + h(p.role || '-') + (p.isImpostor ? ' <span class="badge badge-red">内鬼</span>' : '') + '</td><td>' + (p.isDead ? '死亡' : '存活') + '</td><td>' + (p.tasks ? (p.tasksDone + '/' + p.tasks) : '-') + '</td></tr>';
        }).join('') + '</tbody></table></div></div>';
    }
    html += '<details class="detail-sec"><summary>原始 JSON</summary><pre class="raw-json">' + h(JSON.stringify(r, null, 2)) + '</pre></details>';
    openDetailModal(evLabel(kind, r.event || r.kind) + ' · ' + tm(r.time, true), html);
  };
  function openDetailModal(title, html) {
    var ov = el('elDetailModal');
    if (!ov) {
      ov = document.createElement('div'); ov.id = 'elDetailModal'; ov.className = 'modal-overlay';
      ov.innerHTML = '<div class="modal modal-wide"><div class="modal-title-row"><h2 id="elDetailTitle"></h2><button class="btn btn-ghost btn-sm" onclick="closeModal(\'elDetailModal\')">关闭</button></div><div id="elDetailBody"></div></div>';
      ov.addEventListener('click', function (e) { if (e.target === ov) ov.classList.remove('active'); });
      document.body.appendChild(ov);
    }
    el('elDetailTitle').textContent = title; el('elDetailBody').innerHTML = html; ov.classList.add('active');
  }
  window.elDownload = async function () {
    var date = el('elDate').value || todayStr();
    try {
      var headers = {}; if (state.token) headers['Authorization'] = 'Bearer ' + state.token;
      var isConsole = el_state.kind === 'console';
      var url = isConsole ? '/api/consolelogs/download?date=' + date : '/api/eventlogs/download?kind=' + el_state.kind + '&date=' + date;
      var res = await fetch(baseUrl() + url, { headers: headers });
      if (!res.ok) { toast('这一天没有日志文件', 'error'); return; }
      var blob = await res.blob(); var a = document.createElement('a');
      a.href = URL.createObjectURL(blob); a.download = el_state.kind + '-' + date + (isConsole ? '.log' : '.jsonl'); document.body.appendChild(a); a.click();
      setTimeout(function () { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
    } catch (e) { toast('下载失败：' + e.message, 'error'); }
  };
  window.elToggleAuto = function () {
    if (el_state.timer) { clearInterval(el_state.timer); el_state.timer = null; el('elAutoBtn').textContent = '自动刷新：关'; el('elAutoBtn').classList.remove('btn-on'); return; }
    el_state.timer = setInterval(function () { if (window._currentTab === 'eventlogs' && state.connected) window.elLoad(); }, 5000);
    el('elAutoBtn').textContent = '自动刷新：开'; el('elAutoBtn').classList.add('btn-on');
  };
  ['elRoom', 'elPlayer', 'elText'].forEach(function (id) {
    document.addEventListener('keydown', function (e) { if (e.key === 'Enter' && e.target && e.target.id === id) window.elLoad(); });
  });
  document.addEventListener('change', function (e) {
    if (!e.target) return;
    if (e.target.id === 'elDate' || e.target.id === 'elEvent' || e.target.id === 'elLimit') window.elLoad();
  });

  // ---------------------------------------------------------------- 聊天中心 · 聊天记录（统一日志）
  var chat_state = { timer: null };
  window.refreshChatLogList = async function () {
    var dateEl = el('chatLogDate'); if (!dateEl) return;
    if (!dateEl.value) dateEl.value = todayStr();
    var d = await api('GET', '/api/eventlogs/chatrooms?date=' + dateEl.value);
    var sel = el('chatLogSelect'); var prev = sel.value;
    var rooms = (d && d.rooms) || [];
    sel.innerHTML = '<option value="">全部房间（' + rooms.reduce(function (n, r) { return n + r.count; }, 0) + ' 条）</option>' +
      rooms.map(function (r) { return '<option value="' + h(r.code) + '">' + h(r.code) + ' · ' + r.count + ' 条 · 最后 ' + tm(r.last) + '</option>'; }).join('');
    if (prev && rooms.some(function (r) { return r.code === prev; })) sel.value = prev;
    window.loadChatLog();
  };
  window.loadChatLog = async function () {
    var box = el('chatLogBox'); if (!box) return;
    var d = await api('POST', '/api/eventlogs/query', { kind: 'chat', date: (el('chatLogDate') || {}).value || todayStr(), room: el('chatLogSelect').value, limit: 400 });
    if (!d || !d.success) { box.innerHTML = '<div class="empty-state"><p>' + h((d && d.message) || '加载失败') + '</p></div>'; return; }
    var recs = (d.records || []).slice().reverse();
    if (!recs.length) { box.innerHTML = '<div class="empty-state"><p>这一天' + (el('chatLogSelect').value ? '这个房间' : '') + '还没有聊天记录</p></div>'; return; }
    var atBottom = box.scrollHeight - box.scrollTop - box.clientHeight < 40;
    var showRoom = !el('chatLogSelect').value;
    box.innerHTML = recs.map(function (r) {
      var kind = r.kind; var p = r.player;
      var sender = p ? (p.name || p.clientName) : r.senderName;
      var target = r.targets && r.targets.length ? ' → ' + r.targets.map(function (t) { return t.name; }).join('、') : '';
      return '<div class="chat-msg' + (r.cancelled ? ' is-cancelled' : '') + '"><span class="time">' + tm(r.time) + '</span>' +
        (showRoom ? '<span class="room-tag">' + h(r.room && r.room.code || '-') + '</span>' : '') +
        '<span class="type-tag t-' + h(kind) + '">' + h(evLabel('chat', kind)) + '</span>' +
        '<span class="sender" title="' + h(p ? ('好友码 ' + (p.friendCode || '-') + ' · IP ' + (p.ip || '-')) : '') + '">' + h(sender) + h(target) + '</span>' +
        '<span class="msg">' + h(r.message) + (r.detail ? ' <span class="muted">（' + h(r.detail) + '）</span>' : '') + '</span></div>';
    }).join('');
    if (atBottom || !chat_state.loadedOnce) box.scrollTop = box.scrollHeight;
    chat_state.loadedOnce = true;
  };
  window.fetchChatLog = function () { return window.loadChatLog(); };
  window.toggleChatAutoRefresh = function () {
    var btn = el('chatAutoRefreshBtn');
    if (chat_state.timer) { clearInterval(chat_state.timer); chat_state.timer = null; btn.textContent = '自动刷新：关'; btn.classList.remove('btn-on'); return; }
    chat_state.timer = setInterval(function () { if (window._currentTab === 'chat' && state.connected) window.loadChatLog(); }, 3000);
    btn.textContent = '自动刷新：开（3 秒）'; btn.classList.add('btn-on');
  };

  // ---------------------------------------------------------------- 系统监控
  var mon_state = { timer: null };
  function ring(label, pct, sub) {
    var v = Math.max(0, Math.min(100, Number(pct) || 0)); var c = 2 * Math.PI * 30; var level = v >= 90 ? 'crit' : v >= 70 ? 'warn' : 'ok';
    return '<div class="gauge g-' + level + '"><svg viewBox="0 0 72 72"><circle class="g-track" cx="36" cy="36" r="30"/><circle class="g-bar" cx="36" cy="36" r="30" stroke-dasharray="' + (c * v / 100).toFixed(1) + ' ' + c.toFixed(1) + '"/></svg>' +
      '<div class="g-val">' + v.toFixed(v >= 10 ? 0 : 1) + '<small>%</small></div><div class="g-label">' + h(label) + '</div><div class="g-sub">' + sub + '</div></div>';
  }
  function stat(label, value, sub) { return '<div class="gauge g-text"><div class="g-big">' + value + '</div><div class="g-label">' + h(label) + '</div><div class="g-sub">' + (sub || '') + '</div></div>'; }
  function spark(hist) {
    var s = el('sysMonSpark'); if (!s) return;
    if (!hist || hist.length < 2) { s.innerHTML = ''; return; }
    var n = hist.length;
    function line(key) { return hist.map(function (x, i) { return (i * 300 / (n - 1)).toFixed(1) + ',' + (78 - Math.min(100, x[key] || 0) * 0.76).toFixed(1); }).join(' '); }
    s.innerHTML = '<line class="sp-grid" x1="0" y1="40" x2="300" y2="40"/><polyline class="sp-mem" points="' + line('memoryPercent') + '"/><polyline class="sp-cpu" points="' + line('cpuPercent') + '"/>';
  }
  async function loadSysMon() {
    if (!el('sysMonCard')) return;
    var d = await api('GET', '/api/system/monitor');
    if (!d || !d.host) { el('sysMonSpecs').innerHTML = '<div class="muted">' + h((d && d.message) || '服务端不支持系统监控（请更新服务端）') + '</div>'; return; }
    var hst = d.host, pr = d.process, cur = d.current || {};
    el('sysMonHost').textContent = hst.machineName + ' · ' + hst.os;
    var specs = [['CPU 型号', hst.cpuModel], ['逻辑核心', hst.cpuCores + ' 个'], ['内存总量', bytes(hst.memoryTotal || cur.memoryTotal)], ['操作系统', hst.os],
      ['系统架构', hst.osArch], ['运行时', hst.runtime], ['系统已运行', dur(hst.systemUptimeSeconds)], ['服务端已运行', dur(pr.uptimeSeconds)],
      ['服务端进程', 'PID ' + pr.pid + ' · ' + pr.threads + ' 线程']];
    if (hst.loadAverage) specs.push(['系统负载', hst.loadAverage.map(function (x) { return x.toFixed(2); }).join(' / ') + '（1/5/15 分钟）']);
    el('sysMonSpecs').innerHTML = '<table class="kv-table">' + specs.map(function (x) { return '<tr><th>' + x[0] + '</th><td>' + h(x[1]) + '</td></tr>'; }).join('') + '</table>';
    el('sysMonGauges').innerHTML =
      ring('CPU 使用率', cur.cpuPercent, hst.cpuCores + ' 核') +
      ring('内存使用率', cur.memoryPercent, bytes(cur.memoryUsed) + ' / ' + bytes(cur.memoryTotal)) +
      ring('服务端 CPU', cur.processCpuPercent, '占整机') +
      stat('服务端内存', bytes(cur.processMemory || pr.workingSet), '托管堆 ' + bytes(pr.gcHeap)) +
      stat('网络', '↓ ' + bytes(cur.netRxPerSec) + '/s', '↑ ' + bytes(cur.netTxPerSec) + '/s');
    spark(d.history);
    el('sysMonDisks').innerHTML = (d.disks || []).map(function (k) {
      var lvl = k.usedPercent >= 90 ? 'crit' : k.usedPercent >= 75 ? 'warn' : 'ok';
      return '<div class="disk"><div class="disk-head"><strong>' + h(k.name) + '</strong><span class="muted">' + h([k.label, k.format, k.type].filter(Boolean).join(' · ')) + '</span><span class="spacer"></span><span>' + k.usedPercent.toFixed(1) + '%</span></div>' +
        '<div class="bar"><div class="bar-fill b-' + lvl + '" style="width:' + Math.min(100, k.usedPercent) + '%"></div></div>' +
        '<div class="disk-foot muted">已用 ' + bytes(k.total - k.free) + ' · 可用 ' + bytes(k.free) + ' · 共 ' + bytes(k.total) + '</div></div>';
    }).join('') || '<div class="muted">没有读取到磁盘信息</div>';
  }
  function startMon() {
    loadSysMon();
    if (mon_state.timer) return;
    mon_state.timer = setInterval(function () {
      if (window._currentTab !== 'dashboard' || !state.connected) { clearInterval(mon_state.timer); mon_state.timer = null; return; }
      loadSysMon();
    }, 3000);
  }


  // ---------------------------------------------------------------- QQ message template editor
  // 工具栏、占位符和预览都按 .tpl-editor 生成；预览走服务端同一套渲染（/api/monitor/preview）。
  var TPL_MD = [
    ['标题', 'line', '## ', '在行首加 ## ，显示为标题'],
    ['加粗', 'wrap', '**', '选中文字后点击，两边加 **'],
    ['斜体', 'wrap', '*', '选中文字后点击，两边加 *'],
    ['删除线', 'wrap', '~~', '选中文字后点击，两边加 ~~'],
    ['引用', 'line', '> ', '在行首加 > ，显示为引用块'],
    ['列表', 'line', '- ', '在每行行首加 - ，显示为列表'],
    ['分割线', 'insert', '\n***\n', '插入一条分割线'],
  ];
  var TPL_VARS = {
    msg: [['{server}', '服务器名'], ['{count}', '房间数'], ['{rooms}', '房间列表'], ['{time}', '时间'], ['{date}', '日期']],
    row: [['{code}', '房间号'], ['{players}', '人数'], ['{max}', '人数上限'], ['{host}', '房主'], ['{state}', '状态'],
      ['{public}', '公开/私密'], ['{map}', '地图'], ['{impostors}', '内鬼数'], ['{remark}', '备注']],
  };
  var tpl_timers = {};

  function tplFormat() { var f = el('monitorMessageFormat'); return f ? f.value : 'markdown'; }

  function tplReplace(ta, start, end, text, selStart, selEnd) {
    ta.focus();
    ta.setSelectionRange(start, end);
    // execCommand 保留撤销记录（Ctrl+Z 可撤销）；不支持时直接改 value。
    var ok = false;
    try { ok = document.execCommand('insertText', false, text); } catch (e) { ok = false; }
    if (!ok) ta.value = ta.value.slice(0, start) + text + ta.value.slice(end);
    ta.setSelectionRange(selStart, selEnd);
    ta.dispatchEvent(new Event('input', { bubbles: true }));
  }

  function tplApply(id, mode, token) {
    var ta = el(id); if (!ta) return;
    var v = ta.value, a = ta.selectionStart, b = ta.selectionEnd;
    if (mode === 'wrap') {
      var sel = v.slice(a, b) || '文字';
      tplReplace(ta, a, b, token + sel + token, a + token.length, a + token.length + sel.length);
    } else if (mode === 'line') {
      var ls = v.lastIndexOf('\n', a - 1) + 1;
      var le = v.indexOf('\n', b); if (le < 0) le = v.length;
      var lines = v.slice(ls, le).split('\n');
      var all = lines.every(function (l) { return l.indexOf(token) === 0; });
      var out = lines.map(function (l) { return all ? l.slice(token.length) : token + l; }).join('\n');
      tplReplace(ta, ls, le, out, ls, ls + out.length);
    } else {
      tplReplace(ta, a, b, token, a + token.length, a + token.length);
    }
  }
  window.tplApply = tplApply;

  function tplGrow(ta) {
    if (ta.closest('.tpl-full')) return;
    ta.style.height = 'auto';
    ta.style.height = Math.min(640, Math.max(220, ta.scrollHeight + 4)) + 'px';
  }

  function mdInline(t) {
    return t
      .replace(/`([^`]+)`/g, '<code>$1</code>')
      .replace(/\*\*([^*]+)\*\*/g, '<b>$1</b>')
      .replace(/__([^_]+)__/g, '<b>$1</b>')
      .replace(/~~([^~]+)~~/g, '<s>$1</s>')
      .replace(/(^|[^*])\*([^*\s][^*]*)\*/g, '$1<i>$2</i>')
      .replace(/(^|[^_])_([^_\s][^_]*)_/g, '$1<i>$2</i>');
  }

  // QQ Markdown 的常用子集：标题、引用、列表、分割线、加粗、斜体、删除线、行内代码。
  function mdRender(text) {
    var out = [], list = false;
    h(text).split('\n').forEach(function (line) {
      var m;
      var isItem = /^\s*[-*+]\s+/.test(line) && !/^\s*\*\*\*\s*$/.test(line);
      if (list && !isItem) { out.push('</ul>'); list = false; }
      if ((m = line.match(/^(#{1,6})\s+(.*)$/))) out.push('<div class="md-h md-h' + m[1].length + '">' + mdInline(m[2]) + '</div>');
      else if (/^\s*(\*\*\*+|---+|___+)\s*$/.test(line)) out.push('<hr>');
      else if ((m = line.match(/^&gt;\s?(.*)$/))) out.push('<div class="md-quote">' + mdInline(m[1]) + '</div>');
      else if (isItem) { if (!list) { out.push('<ul>'); list = true; } out.push('<li' + (/^\s{2,}/.test(line) ? ' class="md-sub"' : '') + '>' + mdInline(line.replace(/^\s*[-*+]\s+/, '')) + '</li>'); }
      else if (!line.trim()) out.push('<div class="md-gap"></div>');
      else out.push('<div>' + mdInline(line) + '</div>');
    });
    if (list) out.push('</ul>');
    return out.join('');
  }

  async function tplPreview(id) {
    var ed = document.querySelector('.tpl-editor[data-tpl="' + id + '"]'); if (!ed) return;
    var ta = el(id), box = el(id + 'Preview'), note = el(id + 'Note'), cnt = el(id + 'Count');
    if (cnt) cnt.textContent = ta.value.length + ' 字';
    var fmt = tplFormat();
    var line = el('monitorRoomLineTemplate'), empty = el('monitorEmptyRoomsText');
    var d = await api('POST', '/api/monitor/preview', {
      kind: ed.getAttribute('data-kind'), template: ta.value, format: fmt,
      serverName: (el('monitorServerName') || {}).value || '',
      roomLineTemplate: line ? line.value : null,
      emptyRoomsText: empty ? empty.value : null,
    });
    if (!d || !d.success) {
      box.innerHTML = '<div class="muted">预览失败：' + h((d && d.message) || '服务器没有响应') + '</div>';
      return;
    }
    box.classList.toggle('plain', d.format === 'plain');
    box.innerHTML = d.format === 'plain' ? '<pre>' + h(d.text) + '</pre>' : mdRender(d.text);
    if (note) note.textContent = (d.sample ? '示例房间' : '当前在线房间') + ' · ' + (d.format === 'plain' ? '纯文本' : 'Markdown');
  }

  function tplSchedule(id, delay) {
    clearTimeout(tpl_timers[id]);
    tpl_timers[id] = setTimeout(function () { tplPreview(id); }, delay == null ? 350 : delay);
  }

  function tplScheduleAll() {
    document.querySelectorAll('.tpl-editor').forEach(function (ed) { tplSchedule(ed.getAttribute('data-tpl')); });
  }

  // 全屏编辑：编辑框和预览铺满窗口，Esc 或再点一次按钮退出。
  window.tplToggleFull = function (id) {
    var ed = document.querySelector('.tpl-editor[data-tpl="' + id + '"]'); if (!ed) return;
    var on = !ed.classList.contains('tpl-full');
    document.querySelectorAll('.tpl-editor.tpl-full').forEach(function (x) { x.classList.remove('tpl-full'); x.querySelector('.tpl-full-btn').textContent = '全屏编辑'; });
    document.body.classList.toggle('tpl-full-open', on);
    if (on) { ed.classList.add('tpl-full'); ed.querySelector('.tpl-full-btn').textContent = '退出全屏（Esc）'; }
    var ta = el(id); ta.style.height = on ? '' : 'auto'; if (!on) tplGrow(ta); ta.focus();
  };

  function tplSyncBars() {
    var plain = tplFormat() === 'plain';
    document.querySelectorAll('.tpl-bar .tpl-md').forEach(function (b) {
      b.disabled = plain;
      b.title = plain ? '纯文本排版下 Markdown 不会被渲染，符号会原样显示' : b.getAttribute('data-tip');
    });
  }

  function tplRefreshAll() {
    tplSyncBars();
    document.querySelectorAll('.tpl-editor').forEach(function (ed) {
      var id = ed.getAttribute('data-tpl'); tplGrow(el(id)); tplSchedule(id, 0);
    });
  }
  window.tplRefreshAll = tplRefreshAll;

  function initTplEditors() {
    document.querySelectorAll('.tpl-editor').forEach(function (ed) {
      var id = ed.getAttribute('data-tpl'), bar = ed.querySelector('.tpl-bar'), ta = el(id);
      if (!bar || !ta || bar.childElementCount) return;
      var html = '<span class="rich-label">格式</span>';
      TPL_MD.forEach(function (b, i) {
        html += '<button type="button" class="btn btn-secondary btn-xs rich-btn tpl-md" data-i="' + i + '" data-tip="' + h(b[3]) + '" title="' + h(b[3]) + '">' + b[0] + '</button>';
      });
      html += '<button type="button" class="btn btn-secondary btn-xs rich-btn tpl-cmd" data-cmd="undo" title="撤销（Ctrl+Z）">撤销</button>' +
        '<button type="button" class="btn btn-secondary btn-xs rich-btn tpl-cmd" data-cmd="redo" title="重做（Ctrl+Y）">重做</button>';
      html += '<span class="tpl-sep"></span><span class="rich-label">插入</span>';
      (TPL_VARS[ed.getAttribute('data-vars')] || TPL_VARS.msg).forEach(function (v) {
        html += '<button type="button" class="btn btn-secondary btn-xs rich-btn tpl-var" data-v="' + v[0] + '" title="插入 ' + v[0] + '（' + v[1] + '）">' + v[1] + '</button>';
      });
      bar.innerHTML = html;
      bar.addEventListener('mousedown', function (e) { if (e.target.closest('button')) e.preventDefault(); });
      bar.addEventListener('click', function (e) {
        var b = e.target.closest('button'); if (!b || b.disabled) return;
        if (b.classList.contains('tpl-md')) { var m = TPL_MD[+b.getAttribute('data-i')]; tplApply(id, m[1], m[2]); }
        else if (b.classList.contains('tpl-cmd')) { ta.focus(); try { document.execCommand(b.getAttribute('data-cmd')); } catch (x) { } }
        else tplApply(id, 'insert', b.getAttribute('data-v'));
      });
      ta.addEventListener('input', function () {
        tplGrow(ta);
        // 房间行模板变了，两条消息的 {rooms} 也跟着变。
        if (ed.getAttribute('data-kind') === 'rows') tplScheduleAll(); else tplSchedule(id);
      });
      ta.addEventListener('keydown', function (e) {
        if (!(e.ctrlKey || e.metaKey) || tplFormat() === 'plain') return;
        if (e.key === 'b' || e.key === 'B') { e.preventDefault(); tplApply(id, 'wrap', '**'); }
        else if (e.key === 'i' || e.key === 'I') { e.preventDefault(); tplApply(id, 'wrap', '*'); }
      });
    });
    ['monitorServerName', 'monitorEmptyRoomsText'].forEach(function (x) {
      var i = el(x); if (i) i.addEventListener('input', tplScheduleAll);
    });
    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') { var f = document.querySelector('.tpl-editor.tpl-full'); if (f) tplToggleFull(f.getAttribute('data-tpl')); }
    });
  }

  // app.js 里这三个函数直接改 textarea.value，不会触发 input 事件；包一层，改完刷新预览。
  ['loadMonitorSettings', 'resetMonitorTemplate', 'onMonitorFormatChange'].forEach(function (name) {
    var orig = window[name];
    if (typeof orig !== 'function') return;
    window[name] = function () {
      var r = orig.apply(this, arguments);
      Promise.resolve(r).then(tplRefreshAll);
      return r;
    };
  });

  // ---------------------------------------------------------------- tab hook
  var origSwitch = window.switchTab;
  window.switchTab = function (name) {
    origSwitch(name);
    if (name === 'eventlogs') { if (!el('elEvent').options.length) window.elSwitch(el_state.kind); else window.elLoad(); }
    if (name === 'dashboard') startMon();
  };

  function init() {
    // app.js 在加载时会把保存的原始值写回 data-theme（比如 system），这里统一按主题规则重新解析。
    document.documentElement.setAttribute('data-theme', resolveTheme(currentMode()));
    applyIcons(); window.syncModeRow(); initTplEditors();
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
})();
