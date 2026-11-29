// ============== 全局选项搜索 ==============
// 顶栏搜索框：在所有页面的设置项中查找（页面、卡片标题、表单项名称、输入框提示、下拉选项）。
//   · 索引每次打开时按当前页面内容重建，所以切换语言后搜的就是当前语言的文字；
//   · 点结果 → 切到对应页面、滚动到该项并高亮闪烁，输入框自动聚焦；
//   · 快捷键：Ctrl+K / ⌘K 或 "/" 聚焦，↑↓ 选择，Enter 打开，Esc 关闭；
//   · 非管理员看不到仅管理员可用的页面里的选项。
(function () {
  'use strict';

  var TW = {
    '搜索选项…': '搜尋選項…', '没有找到匹配的选项': '沒有找到相符的選項',
    '页面': '頁面', '卡片': '卡片', '外观设置': '外觀設定', '语言': '語言',
    '个结果': '個結果', '仅显示前': '僅顯示前'
  };
  var EN = {
    '搜索选项…': 'Search settings…', '没有找到匹配的选项': 'No matching settings',
    '页面': 'Page', '卡片': 'Section', '外观设置': 'Appearance', '语言': 'Language',
    '个结果': ' results', '仅显示前': 'showing first'
  };
  window.PANEL_I18N = window.PANEL_I18N || {};
  window.PANEL_I18N['zh-TW'] = Object.assign(window.PANEL_I18N['zh-TW'] || {}, TW);
  window.PANEL_I18N['en'] = Object.assign(window.PANEL_I18N['en'] || {}, EN);

  var MAX_RESULTS = 40;
  var input, panel, items = [], results = [], cursor = -1;

  function tr(s) { try { return typeof window.t === 'function' ? window.t(s) : s; } catch (e) { return s; } }
  function clean(s) { return (s || '').replace(/\s+/g, ' ').trim(); }
  function esc(s) {
    return String(s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  }

  function isAdmin() {
    try { return typeof state === 'undefined' || state.role === 'admin'; } catch (e) { return true; }
  }
  function adminOnly(tab) {
    try { return typeof ADMIN_TABS !== 'undefined' && ADMIN_TABS.indexOf(tab) >= 0; } catch (e) { return false; }
  }

  // 标签文字：去掉里面的"恢复默认"之类的链接和按钮
  function labelText(label) {
    if (!label) return '';
    var c = label.cloneNode(true);
    Array.prototype.forEach.call(c.querySelectorAll('a,button,input,select,textarea'), function (n) { n.remove(); });
    return clean(c.textContent);
  }

  function extraWords(scope) {
    var words = [];
    Array.prototype.forEach.call(scope.querySelectorAll('input[placeholder],textarea[placeholder]'), function (el) {
      words.push(el.getAttribute('placeholder'));
    });
    Array.prototype.forEach.call(scope.querySelectorAll('select option'), function (o) { words.push(o.textContent); });
    Array.prototype.forEach.call(scope.querySelectorAll('[id]'), function (el) { words.push(el.id); });
    return clean(words.join(' '));
  }

  function tabName(tab) {
    var b = document.querySelector('.sidebar .tab[data-tab="' + tab + '"] span:last-child');
    return b ? clean(b.textContent) : tab;
  }

  function buildIndex() {
    items = [];
    var admin = isAdmin();

    Array.prototype.forEach.call(document.querySelectorAll('.main > .tab-content[id^="tab-"]'), function (page) {
      var tab = page.id.slice(4);
      if (!admin && adminOnly(tab)) return;
      var pName = tabName(tab);
      var desc = page.querySelector('.page-head .page-desc');

      items.push({ kind: 'page', tab: tab, el: page.querySelector('.page-head') || page, label: pName, path: tr('页面'), extra: desc ? clean(desc.textContent) : '' });

      Array.prototype.forEach.call(page.querySelectorAll('.card'), function (card) {
        if (card.closest('table')) return;
        var h = card.querySelector('.card-head h3');
        var cName = h ? clean(h.textContent) : '';
        if (cName) {
          items.push({ kind: 'card', tab: tab, el: card, label: cName, path: pName, extra: '' });
        }

        var seen = [];
        Array.prototype.forEach.call(card.querySelectorAll('.form-group'), function (g) {
          if (g.closest('table') || g.closest('.modal')) return;
          var l = labelText(g.querySelector(':scope > label'));
          if (!l || l === ' ') return;
          seen.push(g);
          items.push({ kind: 'item', tab: tab, el: g, label: l, path: pName + (cName ? ' › ' + cName : ''), extra: extraWords(g) });
        });

        // 不在 form-group 里的勾选项（如"记住密码"一类）
        Array.prototype.forEach.call(card.querySelectorAll('label'), function (l) {
          if (l.closest('.form-group') || l.closest('table') || !l.querySelector('input[type="checkbox"],input[type="radio"]')) return;
          var txt = labelText(l);
          if (txt) items.push({ kind: 'item', tab: tab, el: l, label: txt, path: pName + (cName ? ' › ' + cName : ''), extra: extraWords(l) });
        });
      });
    });

    // 顶栏：外观、语言
    Array.prototype.forEach.call(document.querySelectorAll('#themePanel .tp-title'), function (tt) {
      items.push({ kind: 'theme', el: tt, label: clean(tt.textContent), path: tr('外观设置'), extra: '' });
    });
    var lang = document.getElementById('langSelect');
    if (lang) items.push({ kind: 'lang', el: lang, label: tr('语言') + ' / Language', path: '', extra: extraWords(lang.parentNode || lang) });
  }

  function score(it, terms) {
    var label = it.label.toLowerCase();
    var hay = (label + ' ' + it.path + ' ' + it.extra).toLowerCase();
    var s = 0;
    for (var i = 0; i < terms.length; i++) {
      var q = terms[i];
      if (hay.indexOf(q) < 0) return -1;
      if (label === q) s += 100;
      else if (label.indexOf(q) === 0) s += 60;
      else if (label.indexOf(q) >= 0) s += 40;
      else if (it.path.toLowerCase().indexOf(q) >= 0) s += 15;
      else s += 5;
    }
    if (it.kind === 'item') s += 3;
    return s;
  }

  function mark(text, terms) {
    var out = esc(text);
    terms.forEach(function (q) {
      if (!q) return;
      var re = new RegExp('(' + q.replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + ')', 'ig');
      out = out.replace(re, '<mark>$1</mark>');
    });
    return out;
  }

  function icon(kind) {
    return { page: '📄', card: '🗂', item: '⚙️', theme: '🎨', lang: '🌐' }[kind] || '•';
  }

  function render(query) {
    var terms = clean(query).toLowerCase().split(' ').filter(Boolean);
    if (!terms.length) { hide(); return; }

    var scored = [];
    items.forEach(function (it, i) {
      var s = score(it, terms);
      if (s >= 0) scored.push({ it: it, s: s, i: i });
    });
    scored.sort(function (a, b) { return b.s - a.s || a.i - b.i; });
    var total = scored.length;
    results = scored.slice(0, MAX_RESULTS).map(function (x) { return x.it; });
    cursor = results.length ? 0 : -1;

    if (!results.length) {
      panel.innerHTML = '<div class="gs-empty">' + esc(tr('没有找到匹配的选项')) + '</div>';
    } else {
      var html = results.map(function (it, i) {
        return '<div class="gs-item' + (i === cursor ? ' active' : '') + '" data-i="' + i + '">'
          + '<span class="gs-ico">' + icon(it.kind) + '</span>'
          + '<span class="gs-text"><span class="gs-label">' + mark(it.label, terms) + '</span>'
          + (it.path ? '<span class="gs-path">' + esc(it.path) + '</span>' : '') + '</span></div>';
      }).join('');
      var foot = total > results.length
        ? '<div class="gs-foot">' + total + tr('个结果') + ' · ' + tr('仅显示前') + ' ' + results.length + '</div>'
        : '<div class="gs-foot">' + total + tr('个结果') + '</div>';
      panel.innerHTML = html + foot;
    }
    show();
  }

  function place() {
    var r = input.getBoundingClientRect();
    var vw = window.innerWidth || document.documentElement.clientWidth;
    var w = Math.min(Math.max(r.width, 360), vw - 24);
    var left = Math.min(Math.max(12, r.left), vw - w - 12);
    panel.style.left = left + 'px';
    panel.style.top = (r.bottom + 6) + 'px';
    panel.style.width = w + 'px';
    panel.style.maxHeight = Math.max(200, (window.innerHeight || 600) - r.bottom - 24) + 'px';
  }

  function show() { place(); panel.classList.add('open'); }
  function hide() { panel.classList.remove('open'); cursor = -1; }

  function setCursor(i) {
    if (!results.length) return;
    cursor = (i + results.length) % results.length;
    Array.prototype.forEach.call(panel.querySelectorAll('.gs-item'), function (el) {
      el.classList.toggle('active', Number(el.getAttribute('data-i')) === cursor);
    });
    var a = panel.querySelector('.gs-item.active');
    if (a && a.scrollIntoView) a.scrollIntoView({ block: 'nearest' });
  }

  function flash(el) {
    if (!el) return;
    el.classList.remove('gs-hit');
    void el.offsetWidth;   // 重新触发动画
    el.classList.add('gs-hit');
    setTimeout(function () { el.classList.remove('gs-hit'); }, 2200);
  }

  function open(it) {
    hide();
    input.blur();
    try { if (window.mobileNav) window.mobileNav.close(); } catch (e) { }

    if (it.kind === 'theme') {
      try { if (typeof toggleThemePanel === 'function') toggleThemePanel(); } catch (e) { }
      flash(it.el);
      return;
    }
    if (it.kind === 'lang') {
      flash(it.el);
      try { it.el.focus(); } catch (e) { }
      return;
    }

    try { if (typeof switchTab === 'function') switchTab(it.tab); } catch (e) { }
    // 等页面切换完成(部分页面切换时会异步加载内容)再滚动
    setTimeout(function () {
      try { it.el.scrollIntoView({ behavior: 'smooth', block: 'center' }); } catch (e) { it.el.scrollIntoView(); }
      flash(it.el);
      if (it.kind === 'item') {
        var ctl = it.el.querySelector('input:not([type="hidden"]):not([readonly]),select,textarea');
        if (ctl) setTimeout(function () { try { ctl.focus({ preventScroll: true }); } catch (e) { } }, 350);
      }
    }, 60);
  }

  function onKey(e) {
    if (e.key === 'ArrowDown') { e.preventDefault(); setCursor(cursor + 1); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setCursor(cursor - 1); }
    else if (e.key === 'Enter') { e.preventDefault(); if (cursor >= 0 && results[cursor]) open(results[cursor]); }
    else if (e.key === 'Escape') { e.preventDefault(); hide(); input.value = ''; input.blur(); }
  }

  function init() {
    input = document.getElementById('globalSearchInput');
    if (!input) return;

    panel = document.createElement('div');
    panel.className = 'gs-panel';
    document.body.appendChild(panel);

    input.addEventListener('focus', function () { buildIndex(); if (input.value) render(input.value); });
    input.addEventListener('input', function () { if (!items.length) buildIndex(); render(input.value); });
    input.addEventListener('keydown', onKey);

    panel.addEventListener('mousedown', function (e) {
      var row = e.target.closest('.gs-item');
      if (!row) return;
      e.preventDefault();
      var it = results[Number(row.getAttribute('data-i'))];
      if (it) open(it);
    });
    panel.addEventListener('mousemove', function (e) {
      var row = e.target.closest('.gs-item');
      if (row && Number(row.getAttribute('data-i')) !== cursor) setCursor(Number(row.getAttribute('data-i')));
    });

    document.addEventListener('mousedown', function (e) {
      if (!panel.classList.contains('open')) return;
      if (e.target === input || panel.contains(e.target)) return;
      hide();
    });
    window.addEventListener('resize', function () { if (panel.classList.contains('open')) place(); });

    document.addEventListener('keydown', function (e) {
      var tag = (e.target && e.target.tagName) || '';
      var typing = tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (e.target && e.target.isContentEditable);
      if ((e.ctrlKey || e.metaKey) && (e.key === 'k' || e.key === 'K')) {
        e.preventDefault(); input.focus(); input.select();
      } else if (e.key === '/' && !typing) {
        e.preventDefault(); input.focus();
      }
    });
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
