'use strict';

const $ = (sel, root = document) => root.querySelector(sel);
const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));

// 同一套网页同时服务学生端和教师端：教师 APK 打开 /m/?role=teacher，
// 原生桥也可以直接声明角色；浏览器里用 ?role= 切换，方便老师分发链接。
const APP_ROLE = (() => {
  const fromUrl = new URLSearchParams(location.search).get('role');
  if (fromUrl === 'teacher' || fromUrl === 'student') return fromUrl;
  const native = window.ShengdongNative;
  if (native && typeof native.role === 'function' && native.role() === 'teacher') return 'teacher';
  return 'student';
})();
const IS_TEACHER = APP_ROLE === 'teacher';

// 支持 /m/?tab=me 这类直达链接（老师发链接、排查问题都好用）。
const START_TAB = (() => {
  const tab = new URLSearchParams(location.search).get('tab');
  const allowed = new Set(['homework', 'practice', 'mistakes', 'report', 'classes', 'homework', 'analysis', 'me']);
  return tab && allowed.has(tab) ? tab : '';
})();

/* ---------------- 外观（深色 / 浅色） ---------------- */

const THEME_KEY = 'sd_theme';
const THEME_MEDIA = window.matchMedia('(prefers-color-scheme: dark)');

function themePref() {
  const saved = localStorage.getItem(THEME_KEY);
  return saved === 'light' || saved === 'dark' ? saved : 'auto';
}

const URL_NIGHT = new URLSearchParams(location.search).get('night');

function resolvedTheme(pref = themePref()) {
  if (pref !== 'auto') return pref;
  // 安卓外壳会把系统明暗通过 ?night= 带进来，优先级高于 matchMedia。
  if (URL_NIGHT === '1' || URL_NIGHT === '0') return URL_NIGHT === '1' ? 'dark' : 'light';
  return THEME_MEDIA.matches ? 'dark' : 'light';
}

function applyTheme(pref = themePref()) {
  const theme = resolvedTheme(pref);
  document.documentElement.dataset.theme = theme;
  const meta = document.querySelector('meta[name="theme-color"]');
  if (meta) meta.setAttribute('content', theme === 'dark' ? '#0f1117' : '#4a61ee');
  $$('[data-theme-choice]').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.themeChoice === pref);
  });

  // 安卓外壳：让状态栏 / 导航栏跟着网页一起明暗。
  const bridge = typeof nativeBridge === 'function' ? nativeBridge() : null;
  if (bridge && typeof bridge.applyTheme === 'function') {
    try { bridge.applyTheme(theme === 'dark'); } catch (e) { }
  }
}

function setTheme(pref) {
  if (pref === 'auto') localStorage.removeItem(THEME_KEY);
  else localStorage.setItem(THEME_KEY, pref);
  applyTheme(pref);
  toast(pref === 'auto' ? '已跟随系统外观' : pref === 'dark' ? '已切换到深色' : '已切换到浅色');
}

// 老版本安卓 WebView 只有 addListener，没有 addEventListener。
const onSystemThemeChange = () => {
  if (themePref() === 'auto') applyTheme('auto');
};
if (THEME_MEDIA.addEventListener) THEME_MEDIA.addEventListener('change', onSystemThemeChange);
else if (THEME_MEDIA.addListener) THEME_MEDIA.addListener(onSystemThemeChange);

function themeSection() {
  const pref = themePref();
  const options = [['auto', '跟随系统'], ['light', '浅色'], ['dark', '深色']];
  return `
    <section class="section">
      <div class="section-head"><div><h2>外观</h2><p>深色模式夜里更护眼</p></div></div>
      <div class="theme-choice">
        ${options.map(([value, label]) =>
          `<button data-theme-choice="${value}" class="${pref === value ? 'active' : ''}">${label}</button>`).join('')}
      </div>
    </section>`;
}

const TYPE_LABELS = {
  choice: '听后选择', short: '听后回答', read: '篇章朗读', situational: '情景问答',
  topic: '话题表达', reaction: '情景反应', picture: '听句子选择图片',
  dialogue: '对话理解', passage: '短文理解', imitate: '模仿朗读', describe: '看图说话'
};
const CHOICE_TYPES = new Set(['choice', 'reaction', 'picture', 'dialogue', 'passage']);
const READ_TYPES = new Set(['read', 'imitate']);
const TOPIC_TYPES = new Set(['topic', 'describe']);

const state = {
  token: localStorage.getItem('sd_token') || '',
  user: null,
  role: APP_ROLE,
  tab: START_TAB || (IS_TEACHER ? 'classes' : 'homework'),
  homework: [],
  catalog: null,
  report: null,
  mistakes: [],
  mistakeCategory: 'all',
  answer: null,
  sheetMode: 'idle',
  rate: Number(localStorage.getItem('sd_rate') || 1),
  // 教师端缓存
  classes: [],
  questions: null,
  analysis: null,
  analysisHomework: 0
};

const esc = (value) => String(value ?? '').replace(/[&<>"']/g, (ch) => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
}[ch]));

const label = (type) => TYPE_LABELS[type] || type || '';
const isChoice = (type) => CHOICE_TYPES.has(type);
const isRead = (type) => READ_TYPES.has(type);
const isTopic = (type) => TOPIC_TYPES.has(type);

function categoryOf(type) {
  if (CHOICE_TYPES.has(type)) return 'choice';
  if (READ_TYPES.has(type)) return 'read';
  if (TOPIC_TYPES.has(type)) return 'topic';
  return 'answer';
}

function toast(message, timeout = 2200) {
  const el = $('#toast');
  el.textContent = message;
  el.classList.remove('hidden');
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => el.classList.add('hidden'), timeout);
}

/* ---------------- 试卷包：下载 / 校验 / 解压 ---------------- */

async function blobToDataUrl(blob) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(new Error('读取试卷素材失败。'));
    reader.readAsDataURL(blob);
  });
}

async function sha256Hex(buffer) {
  if (!(window.crypto && crypto.subtle)) return '';
  const digest = await crypto.subtle.digest('SHA-256', buffer);
  return Array.from(new Uint8Array(digest)).map((b) => b.toString(16).padStart(2, '0')).join('');
}

// 极简 zip 读取：只处理本地试卷包（store / deflate，无加密）。
async function unzip(buffer) {
  const view = new DataView(buffer);
  let eocd = -1;
  for (let i = buffer.byteLength - 22; i >= Math.max(0, buffer.byteLength - 65557); i--) {
    if (view.getUint32(i, true) === 0x06054b50) { eocd = i; break; }
  }
  if (eocd < 0) throw new Error('试卷包格式异常。');

  const count = view.getUint16(eocd + 10, true);
  let offset = view.getUint32(eocd + 16, true);
  const files = new Map();

  for (let i = 0; i < count; i++) {
    if (view.getUint32(offset, true) !== 0x02014b50) break;
    const method = view.getUint16(offset + 10, true);
    const compressedSize = view.getUint32(offset + 20, true);
    const nameLength = view.getUint16(offset + 28, true);
    const extraLength = view.getUint16(offset + 30, true);
    const commentLength = view.getUint16(offset + 32, true);
    const localOffset = view.getUint32(offset + 42, true);
    const name = new TextDecoder().decode(new Uint8Array(buffer, offset + 46, nameLength));
    offset += 46 + nameLength + extraLength + commentLength;

    if (name.endsWith('/')) continue;
    const localNameLength = view.getUint16(localOffset + 26, true);
    const localExtraLength = view.getUint16(localOffset + 28, true);
    const start = localOffset + 30 + localNameLength + localExtraLength;
    const data = new Uint8Array(buffer, start, compressedSize);

    if (method === 0) {
      files.set(name, new Blob([data]));
    } else if (method === 8) {
      if (typeof DecompressionStream === 'undefined') {
        // 安卓要 Chrome 80+，iOS 要 16.4+；老系统只能做不带试卷包的单题练习。
        throw new Error('当前系统版本不支持解压试卷，请升级系统后重试。');
      }
      const stream = new Blob([data]).stream().pipeThrough(new DecompressionStream('deflate-raw'));
      files.set(name, new Blob([await new Response(stream).arrayBuffer()]));
    }
  }

  return files;
}

async function ensurePaper(paperId, expectedSha) {
  const cacheKey = `sd_paper_${paperId}`;
  try {
    const cached = JSON.parse(localStorage.getItem(cacheKey) || 'null');
    if (cached && cached.paper && (!expectedSha || cached.sha === expectedSha)) {
      return cached.paper;
    }
  } catch { }

  toast('正在下载试卷…', 4000);
  const response = await fetch(`/api/papers/${encodeURIComponent(paperId)}/package`, {
    headers: state.token ? { Authorization: 'Bearer ' + state.token } : {}
  });
  if (!response.ok) throw new Error('试卷下载失败，请重试。');

  const buffer = await response.arrayBuffer();
  if (expectedSha) {
    const actual = await sha256Hex(buffer);
    if (actual && actual !== expectedSha) throw new Error('试卷校验失败，请重试。');
  }

  const files = await unzip(buffer);
  const paperBlob = files.get('paper.json');
  if (!paperBlob) throw new Error('试卷包缺少 paper.json。');

  const paper = JSON.parse(await paperBlob.text());
  const assets = {};
  for (const [name, blob] of files) {
    if (name.startsWith('assets/')) assets[name] = await blobToDataUrl(blob);
  }
  for (const section of paper.sections || []) {
    for (const question of section.questions || []) {
      if (question.imageUrl && assets[question.imageUrl]) question.imageUrl = assets[question.imageUrl];
    }
  }

  try {
    localStorage.setItem(cacheKey, JSON.stringify({ sha: expectedSha || '', paper }));
  } catch {
    // 本地空间不足时只用内存里的这一份。
  }
  return paper;
}

function flattenPaper(paper, questionIds) {
  const wanted = new Set(questionIds || []);
  const list = [];
  for (const section of paper.sections || []) {
    for (const q of section.questions || []) {
      if (wanted.size && !wanted.has(q.id)) continue;
      list.push({
        id: q.id,
        type: q.type,
        points: q.points,
        script: q.script,
        question: q.question,
        questionZh: q.questionZh,
        options: q.options || [],
        passage: q.passage,
        topic: q.topic,
        topicZh: q.topicZh,
        prompts: q.prompts || [],
        scenarioEn: q.scenarioEn,
        scenarioZh: q.scenarioZh,
        imageUrl: q.imageUrl,
        tips: q.tips,
        title: q.title,
        prepSeconds: q.prepSeconds || 0,
        answerSeconds: q.answerSeconds || 0,
        sectionId: section.id,
        sectionTitle: section.title,
        sectionInstruction: section.instruction
      });
    }
  }
  if (!list.length && wanted.size) {
    // 老作业的题号可能已随题库改版失效，退回整卷。
    return flattenPaper(paper, []);
  }
  return list;
}

async function api(path, options = {}) {
  const headers = { 'Content-Type': 'application/json' };
  if (state.token) headers.Authorization = 'Bearer ' + state.token;
  let res;
  try {
    res = await fetch('/api' + path, {
      method: options.method || 'GET',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body)
    });
  } catch {
    throw new Error('无法连接服务器，请检查网络。');
  }

  const text = await res.text();
  let data = null;
  if (text) {
    try { data = JSON.parse(text); } catch { data = null; }
  }

  if (res.status === 401 && options.auth !== false) {
    signOut(true);
    throw new Error('登录已失效，请重新登录。');
  }
  if (!res.ok) throw new Error(data?.message || `请求失败（${res.status}）`);
  return data;
}

/* ---------------- 登录 ---------------- */

let authMode = 'login';

function setAuthMode(mode) {
  authMode = mode;
  $$('#authTabs button').forEach((b) => b.classList.toggle('active', b.dataset.mode === mode));
  $('#nameField').classList.toggle('hidden', mode !== 'register');
  $('#authButton').textContent = mode === 'register' ? '注册并登录' : '登录';
  $('#authError').textContent = '';
  $('#passwordInput').autocomplete = mode === 'register' ? 'new-password' : 'current-password';
}

async function submitAuth() {
  const name = $('#nameInput').value.trim();
  const phone = $('#phoneInput').value.trim();
  const password = $('#passwordInput').value;
  const error = $('#authError');
  error.textContent = '';

  if (authMode === 'register' && !name) { error.textContent = '请输入姓名。'; return; }
  if (!/^1[3-9]\d{9}$/.test(phone)) { error.textContent = '请输入有效的 11 位手机号。'; return; }
  if (password.length < 6) { error.textContent = '密码至少 6 位。'; return; }

  const button = $('#authButton');
  button.disabled = true;
  button.textContent = authMode === 'register' ? '正在注册...' : '正在登录...';
  try {
    const auth = authMode === 'register'
      ? await api('/auth/register', { method: 'POST', auth: false, body: { name, phone, password, role: APP_ROLE } })
      : await api('/auth/login', { method: 'POST', auth: false, body: { phone, password } });
    if (auth.user.role !== APP_ROLE) {
      localStorage.removeItem('sd_token');
      throw new Error(IS_TEACHER
        ? '这是学生账号，请在「声动学生」里登录；教师请用教师账号注册或登录。'
        : '这是教师账号，请在「声动教师」里登录；学生请用学生账号注册或登录。');
    }
    state.token = auth.token;
    localStorage.setItem('sd_token', auth.token);
    state.user = auth.user;
    await enterApp();
  } catch (ex) {
    error.textContent = ex.message;
  } finally {
    button.disabled = false;
    button.textContent = authMode === 'register' ? '注册并登录' : '登录';
  }
}

function signOut(silent = false) {
  state.token = '';
  state.user = null;
  localStorage.removeItem('sd_token');
  $('#appScreen').classList.add('hidden');
  $('#loginScreen').classList.remove('hidden');
  $('#passwordInput').value = '';
  if (!silent) toast('已退出登录');
}

async function enterApp() {
  if (!state.token) return;
  const me = await api('/me');
  if (me.role !== APP_ROLE) {
    signOut(true);
    toast(IS_TEACHER ? '当前是学生账号，请用教师账号登录。' : '当前是教师账号，请用学生账号登录。');
    return;
  }
  state.user = me;
  $('#loginScreen').classList.add('hidden');
  $('#appScreen').classList.remove('hidden');
  $('#userInitial').textContent = (me.name || '声').slice(0, 1);
  $$('.tabbar button[data-role]').forEach((button) => {
    const role = button.dataset.role;
    button.classList.toggle('hidden', role !== 'both' && role !== APP_ROLE);
  });
  state.tab = state.tab || (IS_TEACHER ? 'classes' : 'homework');
  await switchTab(state.tab);
}

/* ---------------- 框架 ---------------- */

function setHeader(title, eyebrow = IS_TEACHER ? '声动教师' : '声动') {
  $('#headerTitle').textContent = title;
  $('#headerEyebrow').textContent = eyebrow;
}

async function switchTab(tab) {
  state.tab = tab;
  $$('.tabbar button').forEach((b) => b.classList.toggle('active', b.dataset.tab === tab));
  const view = $('#view');
  view.innerHTML = '<div class="spinner"></div>';

  try {
    if (IS_TEACHER) {
      if (tab === 'classes') {
        setHeader('班级管理');
        await renderTeacherClasses();
      } else if (tab === 'homework') {
        setHeader('作业管理');
        await renderTeacherHomework();
      } else if (tab === 'analysis') {
        setHeader('学情分析');
        await renderTeacherAnalysis();
      } else {
        setHeader('我的');
        renderTeacherMe();
      }
      return;
    }

    if (tab === 'homework') {
      setHeader('我的作业');
      await renderHomework();
    } else if (tab === 'practice') {
      setHeader('专项练习');
      await renderPractice();
    } else if (tab === 'mistakes') {
      setHeader('错题本');
      await renderMistakes();
    } else {
      setHeader('我的');
      await renderMe();
    }
  } catch (ex) {
    view.innerHTML = `<div class="empty">${esc(ex.message)}</div>`;
  }
}

/* ---------------- 作业 ---------------- */

async function renderHomework() {
  state.homework = await api('/homework');
  const list = state.homework;
  if (!list.length) {
    $('#view').innerHTML = '<div class="empty">还没有作业。加入班级后，老师布置的作业会显示在这里。</div>';
    return;
  }

  const cards = list.map((hw) => {
    const statusClass = hw.submitted ? 'done' : hw.status === 'overdue' ? 'overdue' : '';
    const pillClass = hw.submitted ? 'green' : hw.status === 'overdue' ? 'orange' : '';
    const action = hw.submitted ? '查看成绩' : hw.status === 'overdue' ? '补交' : '开始';
    const statusText = hw.submitted ? '已提交' : hw.status === 'overdue' ? '已逾期' : '待完成';
    const scoreText = hw.submitted ? `${hw.myScore ?? 0} / ${hw.totalPoints}` : '';
    return `
      <article class="card hw-card ${statusClass}">
        <span class="accent"></span>
        <div>
          <div class="hw-title">${esc(hw.title)} <span class="pill ${pillClass}">${statusText}</span></div>
          <div class="hw-meta"><span>${esc(hw.className)}</span><span>·</span><span>${hw.questionCount} 题 / ${hw.totalPoints} 分</span></div>
          <div class="hw-meta"><span>截止 ${formatDate(hw.dueAt)}</span></div>
        </div>
        <div class="hw-score">
          <strong>${scoreText}</strong>
          <span>${hw.submitted ? formatDate(hw.mySubmittedAt) : ''}</span>
          <button class="btn ${hw.submitted ? 'ghost' : 'primary'}" style="margin-top:8px;padding:9px 12px;font-size:13px"
            data-action="open-homework" data-id="${hw.id}">${action}</button>
        </div>
      </article>`;
  }).join('');

  $('#view').innerHTML = `<div class="hw">${cards}</div>`;
}

async function openHomework(id) {
  const detail = await api(`/homework/${id}`);
  if (detail.mySubmission) {
    showResult(detail.mySubmission);
    return;
  }
  if (!detail.paperId) throw new Error('这份作业没有关联试卷，请联系老师重新布置。');

  // 接口只给试卷编号与题号，题目和图片都要先下载、解压到本机。
  const paper = await ensurePaper(detail.paperId, detail.packageSha256);
  const questions = flattenPaper(paper, detail.questionIds);
  if (!questions.length) throw new Error('试卷包里没有这份作业的题目。');

  openAnswer({
    title: detail.homework.title,
    subtitle: `${detail.homework.className} · ${questions.length} 题 · ${detail.homework.totalPoints} 分`,
    questions,
    key: `homework-${id}`,
    onSubmit: (answers) => api(`/homework/${id}/submit`, { method: 'POST', body: { answers } })
  });
}

/* ---------------- 专项练习 ---------------- */

async function renderPractice() {
  state.catalog = await api('/practice/catalog');
  const papers = state.catalog.papers.filter((p) => p.paperTheme !== '课文同步');
  const sync = state.catalog.papers.filter((p) => p.paperTheme === '课文同步');
  const types = state.catalog.types;

  const paperCard = (p) => `
    <article class="card paper-card">
      <div class="row"><span class="pill">${esc(p.paperCode)}</span><span class="small">${esc(p.paperTheme)}</span></div>
      <h3>${esc(p.paperTitle)}</h3>
      <div class="small">${p.questionCount} 题 · ${p.totalPoints} 分</div>
      <button class="btn primary" data-action="start-paper" data-paper="${esc(p.paperId)}">开始整套</button>
    </article>`;

  const typeCard = (t) => `
    <article class="card type-card">
      <strong>${esc(t.label)}</strong>
      <span>${t.questionCount} 题 · ${t.totalPoints} 分</span>
      <button class="btn ghost" data-action="start-type" data-type="${esc(t.type)}">专项练习</button>
    </article>`;

  $('#view').innerHTML = `
    <section>
      <div class="section-head"><div><h2>整套模拟</h2><p>按中考流程完成一整套听说练习</p></div></div>
      <div class="block-gap">${papers.map(paperCard).join('') || '<div class="empty">暂无整套练习</div>'}</div>
    </section>
    <section class="section">
      <div class="section-head"><div><h2>课文同步</h2><p>按年级和单元跟读课文</p></div></div>
      <div class="block-gap">${sync.map(paperCard).join('') || '<div class="empty">暂无课文同步内容</div>'}</div>
    </section>
    <section class="section">
      <div class="section-head"><div><h2>按题型突破</h2><p>集中练一种题型，查漏补缺</p></div></div>
      <div class="grid2">${types.map(typeCard).join('')}</div>
    </section>`;
}

async function startPractice(paperId, type) {
  const session = await api('/practice/start', {
    method: 'POST',
    body: paperId ? { paperId } : { type }
  });
  const key = `practice-${session.paperId || 'type'}-${session.type || 'all'}`;
  const paper = await ensurePaper(session.paperId, session.packageSha256);
  const questions = flattenPaper(paper, session.questionIds);
  openAnswer({
    title: session.title,
    subtitle: '专项练习 · 成绩计入学习报告',
    questions,
    key,
    onSubmit: (answers) => api('/practice/submit', {
      method: 'POST',
      body: { paperId: session.paperId, type: session.type, answers }
    })
  });
}

/* ---------------- 错题本 ---------------- */

async function renderMistakes() {
  const book = await api('/student/mistakes');
  state.mistakes = book.items || [];
  const cats = [
    ['all', '全部'], ['choice', '听选'], ['read', '朗读'], ['topic', '表达'], ['answer', '问答']
  ];
  const chips = cats.map(([key, text]) => {
    const active = state.mistakeCategory === key;
    const style = active
      ? 'background:var(--brand);color:#fff;border:1px solid var(--brand)'
      : 'background:#fff;color:var(--muted);border:1px solid var(--line)';
    return `<button class="pill" data-action="mistake-cat" data-cat="${key}" style="${style}">${text}</button>`;
  }).join('');

  const optionText = (m, index) => {
    if (index === null || index === undefined) return '未作答';
    const letter = String.fromCharCode(65 + Number(index));
    return `${letter}. ${(m.options || [])[index] || ''}`.trim();
  };

  const items = state.mistakes
    .filter((m) => state.mistakeCategory === 'all' || categoryOf(m.type) === state.mistakeCategory)
    .map((m) => {
      const your = m.type === 'choice' ? optionText(m, m.selectedIndex) : (m.transcript ? '已语音作答' : '未作答');
      const correct = m.type === 'choice' ? optionText(m, m.correctIndex) : (m.sampleAnswer || '');
      return `
      <article class="card mistake">
        <div class="top">
          <span class="pill orange">${esc(label(m.type))}</span>
          <span class="small">${esc(m.sourceTitle)}</span>
          <span class="small">${formatDate(m.occurredAt)}</span>
          <span style="margin-left:auto" class="pill red">${m.score} / ${m.maxScore}</span>
        </div>
        <div class="q">${esc(m.question)}</div>
        ${m.imageUrl ? `<div class="image-wrap"><img src="${esc(m.imageUrl)}" alt=""></div>` : ''}
        <div class="answer-box">
          <div class="row"><b>你的作答：</b>${esc(your)}</div>
          ${correct ? `<div class="row" style="color:var(--green)"><b>参考答案：</b>${esc(correct)}</div>` : ''}
        </div>
        <div class="feedback">${(m.feedback || []).map((f) => `<p>${esc(f)}</p>`).join('')}</div>
        ${m.explanation ? `<div class="feedback">${esc(m.explanation)}</div>` : ''}
        <div class="small">累计错 ${m.occurrenceCount} 次</div>
      </article>`;
    }).join('');

  $('#view').innerHTML = `
    <div class="section-head" style="margin:0 2px 12px">
      <div><h2 style="font-size:19px">错题本</h2><p>作业和练习中的失分题自动收集</p></div>
      <span class="small">共 ${state.mistakes.length} 道</span>
    </div>
    <div style="display:flex;gap:7px;flex-wrap:wrap;margin-bottom:14px">${chips}</div>
    <div class="block-gap">${items || '<div class="empty">暂时没有这个分类的错题。</div>'}</div>`;
}

/* ---------------- 我的 ---------------- */

async function renderMe() {
  if (!state.report) state.report = await api('/student/report');
  const report = state.report;
  const dims = report.dimensions || {};
  const history = (report.submissions || []).map((item, index) => `
    <button data-action="open-result" data-index="${index}">
      <span><b>${esc(item.homeworkTitle)}</b><br><span>${esc(item.className)} · ${formatDate(item.submittedAt)}</span></span>
      <em>${item.totalScore} / ${item.maxScore}</em>
    </button>`).join('');

  $('#view').innerHTML = `
    <div class="card profile">
      <div class="avatar">${esc((state.user.name || '声').slice(0, 1))}</div>
      <div>
        <h2 style="font-size:19px">${esc(state.user.name)}</h2>
        <div class="small">${esc(state.user.phone)} · 学生</div>
      </div>
    </div>
    <div class="stats">
      <div class="stat"><b>${report.completedCount}</b><span>完成练习</span></div>
      <div class="stat"><b>${report.completedCount ? report.averagePercent.toFixed(1) + '%' : '—'}</b><span>平均得分率</span></div>
      <div class="stat"><b>${report.completedCount ? report.bestPercent.toFixed(1) + '%' : '—'}</b><span>最好成绩</span></div>
    </div>
    <section class="section">
      <div class="section-head"><div><h2>能力维度</h2><p>听力 / 准确 / 流利 / 完整 / 发音</p></div></div>
      <div class="card block-gap">
        ${dimensionBar('听力', dims.listening)}
        ${dimensionBar('准确度', dims.accuracy)}
        ${dimensionBar('流利度', dims.fluency)}
        ${dimensionBar('完整度', dims.completeness)}
        ${dimensionBar('发音', dims.pronunciation)}
      </div>
    </section>
    <section class="section">
      <div class="section-head"><div><h2>提交记录</h2><p>点击查看完整答卷</p></div></div>
      <div class="history">${history || '<div class="empty">完成第一份作业后，这里会生成学习记录。</div>'}</div>
    </section>
    ${themeSection()}
    <section class="section">
      <button class="btn danger block" data-action="logout">退出登录</button>
      <p class="small" style="text-align:center;margin-top:10px">声动 · 手机端 ${location.origin}</p>
    </section>`;
}

function dimensionBar(name, value) {
  const v = Math.max(0, Math.min(100, Number(value) || 0));
  return `<div>
    <div style="display:flex;justify-content:space-between;font-size:12px"><span>${name}</span><b>${v.toFixed(0)}</b></div>
    <div class="progress-bar"><i style="width:${v}%"></i></div>
  </div>`;
}

/* ---------------- 教师端 ---------------- */

async function loadTeacherClasses(force = false) {
  if (!state.classes.length || force) state.classes = await api('/classes');
  return state.classes;
}

async function renderTeacherClasses() {
  const classes = await loadTeacherClasses(true);
  const cards = classes.map((item) => `
    <div class="card" style="margin-bottom:12px">
      <div style="display:flex;justify-content:space-between;align-items:center;gap:10px">
        <div><b style="font-size:17px">${esc(item.name)}</b>
          <div class="small">邀请码 <b style="letter-spacing:2px;color:var(--brand-dark)">${esc(item.joinCode)}</b></div></div>
        <span class="pill">${item.studentCount} 人</span>
      </div>
      <button class="btn ghost block" style="margin-top:12px" data-action="class-students" data-id="${item.id}">查看学生名单</button>
    </div>`).join('');

  $('#view').innerHTML = `
    <section class="section" style="margin-top:0">
      <div class="section-head"><div><h2>新建班级</h2><p>创建后把邀请码发给学生</p></div></div>
      <div class="card">
        <label class="field"><span>班级名称</span><input id="className" maxlength="30" placeholder="例如 初一(1)班"></label>
        <button class="btn primary block" data-action="create-class">创建班级</button>
      </div>
    </section>
    <section class="section">
      <div class="section-head"><div><h2>我的班级</h2><p>共 ${classes.length} 个</p></div></div>
      ${cards || '<div class="empty">还没有班级，先创建一个吧。</div>'}
    </section>`;
}

async function showClassStudents(classId) {
  const info = state.classes.find((item) => item.id === classId);
  const students = await api(`/classes/${classId}/students`);
  const rows = students.map((student) => `
    <div style="display:flex;justify-content:space-between;align-items:center;background:var(--soft);border:1px solid var(--line);border-radius:12px;padding:12px;margin-bottom:8px">
      <span><b>${esc(student.name)}</b><br><span class="small">${esc(student.phone)}</span></span>
      <span class="small">${formatDate(student.joinedAt)}</span>
    </div>`).join('');

  $('#view').innerHTML = `
    <button class="btn ghost" data-action="back-classes" style="margin-bottom:14px">← 返回班级</button>
    <div class="card profile">
      <div class="avatar">${esc((info?.name || '班').slice(0, 1))}</div>
      <div><h2 style="font-size:19px">${esc(info?.name || '班级')}</h2>
        <div class="small">邀请码 ${esc(info?.joinCode || '')} · ${students.length} 名学生</div></div>
    </div>
    <section class="section">
      <div class="section-head"><div><h2>学生名单</h2><p>学生用邀请码加入后出现在这里</p></div></div>
      ${rows || '<div class="empty">还没有学生加入，把邀请码发给他们。</div>'}
    </section>`;
}

async function loadTeacherHomework(force = false) {
  if (!state.homework.length || force) state.homework = await api('/homework');
  return state.homework;
}

async function ensureQuestionPapers() {
  if (!state.questions) state.questions = await api('/questions');
  const map = new Map();
  for (const question of state.questions) {
    if (!map.has(question.paperId)) {
      map.set(question.paperId, {
        id: question.paperId,
        code: question.paperCode,
        title: question.paperTitle,
        count: 0
      });
    }
    map.get(question.paperId).count += 1;
  }
  return [...map.values()];
}

async function renderTeacherHomework() {
  const [homework, classes, papers] = await Promise.all([
    loadTeacherHomework(true),
    loadTeacherClasses(true),
    ensureQuestionPapers()
  ]);

  const rows = homework.map((item) => `
    <div class="card" style="margin-bottom:10px">
      <div style="display:flex;justify-content:space-between;gap:10px">
        <div><b style="font-size:15px">${esc(item.title)}</b>
          <div class="small">${esc(item.className)} · 截止 ${formatDate(item.dueAt)} · ${item.questionCount} 题</div></div>
        <span class="pill ${item.studentCount > 0 && item.submissionCount >= item.studentCount ? 'green' : 'orange'}">${item.submissionCount}/${item.studentCount}</span>
      </div>
    </div>`).join('');
  const classOptions = classes.map((item) => `<option value="${item.id}">${esc(item.name)}</option>`).join('');
  const paperOptions = papers
    .map((paper) => `<option value="${esc(paper.id)}">${esc(paper.code)} · ${esc(paper.title)}（${paper.count} 题）</option>`)
    .join('');

  $('#view').innerHTML = `
    <section class="section" style="margin-top:0">
      <div class="section-head"><div><h2>布置作业</h2><p>选班级和整套试卷，一键发布</p></div></div>
      <div class="card">
        <label class="field"><span>班级</span><select id="hwClass">${classOptions || '<option value="0">请先创建班级</option>'}</select></label>
        <label class="field"><span>试卷</span><select id="hwPaper">${paperOptions}</select></label>
        <label class="field"><span>作业标题</span><input id="hwTitle" maxlength="40" placeholder="例如 第一单元听说小测"></label>
        <label class="field"><span>截止时间</span><select id="hwDays">
          <option value="1">1 天后</option><option value="3">3 天后</option>
          <option value="7" selected>7 天后</option><option value="30">30 天后</option>
        </select></label>
        <button class="btn primary block" data-action="create-homework">发布作业</button>
        ${classes.length ? '' : '<p class="small" style="margin:10px 0 0">还没有班级，请先到「班级」页创建。</p>'}
      </div>
    </section>
    <section class="section">
      <div class="section-head"><div><h2>已布置</h2><p>共 ${homework.length} 份</p></div></div>
      ${rows || '<div class="empty">还没有布置作业。</div>'}
    </section>`;
}

async function renderTeacherAnalysis(homeworkId) {
  const homework = await loadTeacherHomework();
  if (!homework.length) {
    $('#view').innerHTML = '<div class="empty">还没有布置作业，先创建一份再来看学情。</div>';
    return;
  }

  const current = Number(homeworkId) || state.analysisHomework || homework[0].id;
  state.analysisHomework = current;
  const data = await api(`/homework/${current}/analysis`);
  const options = homework
    .map((item) => `<option value="${item.id}"${item.id === current ? ' selected' : ''}>${esc(item.title)} · ${esc(item.className)}</option>`)
    .join('');
  const rows = (data.questions || []).map((question) => `
    <div style="background:var(--soft);border:1px solid var(--line);border-radius:12px;padding:12px;margin-bottom:8px">
      <div style="display:flex;justify-content:space-between;align-items:center;gap:10px">
        <span><b>第 ${question.number} 题</b> <span class="pill">${esc(label(question.type))}</span></span>
        <em style="font-style:normal;color:var(--brand-dark);font-weight:700">${Number(question.averagePercent || 0).toFixed(1)}%</em>
      </div>
      <p class="small" style="margin:8px 0 4px;line-height:1.6">${esc((question.question || '').slice(0, 70))}</p>
      <span class="small">作答 ${question.answeredCount} 人${question.correctRate == null ? '' : ` · 正确率 ${Number(question.correctRate).toFixed(1)}%`}</span>
    </div>`).join('');

  $('#view').innerHTML = `
    <section class="section" style="margin-top:0">
      <div class="section-head"><div><h2>选择作业</h2><p>按题目看掌握情况</p></div></div>
      <div class="card"><label class="field" style="margin:0"><span>作业</span><select id="analysisPick">${options}</select></label></div>
    </section>
    <div class="stats">
      <div class="stat"><b>${data.submissionCount}/${data.studentCount}</b><span>提交人数</span></div>
      <div class="stat"><b>${Number(data.averagePercent || 0).toFixed(1)}%</b><span>平均分</span></div>
      <div class="stat"><b>${Number(data.highestPercent || 0).toFixed(1)}%</b><span>最高分</span></div>
    </div>
    <section class="section">
      <div class="section-head"><div><h2>题目掌握</h2><p>得分率越低越需要讲评</p></div></div>
      ${rows || '<div class="empty">还没有学生提交，暂时没有学情数据。</div>'}
    </section>`;
}

function renderTeacherMe() {
  $('#view').innerHTML = `
    <div class="card profile">
      <div class="avatar">${esc((state.user.name || '师').slice(0, 1))}</div>
      <div><h2 style="font-size:19px">${esc(state.user.name)}</h2><div class="small">${esc(state.user.phone)} · 教师</div></div>
    </div>
    <section class="section">
      <div class="card">
        <h2 style="font-size:16px;margin:0 0 10px">手机教师端</h2>
        <p class="small" style="line-height:1.9;margin:0">可以创建班级、查看学生名单、整卷布置作业、按题目查看学情。题库编辑、导入与答卷批阅请使用 Windows 教师端。</p>
      </div>
    </section>
    ${themeSection()}
    <section class="section">
      <button class="btn danger block" data-action="logout">退出登录</button>
      <p class="small" style="text-align:center;margin-top:10px">声动教师 · ${location.origin}</p>
    </section>`;
}

/* ---------------- 答题 ---------------- */

function draftStorageKey(key) {
  return `sd_draft_${state.user?.id || 0}_${key}`;
}

function loadDraft(key, questions) {
  try {
    const raw = localStorage.getItem(draftStorageKey(key));
    if (!raw) return null;
    const items = JSON.parse(raw);
    if (!Array.isArray(items)) return null;
    return questions.map((q) => {
      const found = items.find((i) => i.questionId === q.id);
      return {
        questionId: q.id,
        selectedIndex: found?.selectedIndex ?? null,
        transcript: found?.transcript || '',
        durationMs: found?.durationMs || 0,
        levels: found?.levels || [],
        confidence: found?.confidence || 0
      };
    });
  } catch { return null; }
}

function saveDraft() {
  const a = state.answer;
  if (!a || a.submitted) return;
  try {
    localStorage.setItem(draftStorageKey(a.key), JSON.stringify(a.answers));
  } catch { /* 忽略存储失败 */ }
}

function clearDraft(key) {
  try { localStorage.removeItem(draftStorageKey(key)); } catch { /* ignore */ }
}

function openAnswer({ title, subtitle, questions, key, onSubmit }) {
  const restored = loadDraft(key, questions);
  state.answer = {
    title, subtitle, key, questions, onSubmit,
    index: 0,
    answers: restored || questions.map((q) => ({
      questionId: q.id, selectedIndex: null, transcript: '', durationMs: 0, levels: [], confidence: 0
    })),
    submitted: false
  };
  state.sheetMode = 'answer';
  $('#sheet').classList.remove('hidden');
  $('#sheetTitle').textContent = title;
  $('#sheetSubtitle').textContent = subtitle || '';
  if (restored) toast('已恢复上次作答');
  renderQuestion();
}

/* ---------------- 手机端考试计时 ---------------- */

let mobileTimer = null;
/* 答题底栏那个蓝色圆钮：选择题切换暂停计时，口语题开始/停止录音 */
let timerPaused = false;
let speechActive = false;

function prepOf(q) {
  const v = Number(q.prepSeconds) || 0;
  if (v > 0) return v;
  return { read: 30, imitate: 5, topic: 120, describe: 120, short: 5, situational: 5 }[q.type] || 3;
}

function answerOf(q) {
  const v = Number(q.answerSeconds) || 0;
  if (v > 0) return v;
  return { read: 50, imitate: 15, topic: 60, describe: 60, short: 10, situational: 10 }[q.type] || 3;
}

function stopMobileTimer() {
  if (mobileTimer) {
    clearInterval(mobileTimer.handle);
    mobileTimer = null;
  }
}

function startMobileTimer(question) {
  stopMobileTimer();
  const a = state.answer;
  if (!a) return;

  // 换题后计时重新跑，不要带着上一题的暂停状态。
  timerPaused = false;

  const newSection = a.lastSectionId !== question.sectionId;
  a.lastSectionId = question.sectionId;
  const phase = newSection && question.sectionInstruction ? 'intro' : (prepOf(question) > 0 ? 'prep' : 'answer');
  mobileTimer = {
    index: a.index,
    phase,
    remaining: phase === 'intro' ? 8 : phase === 'prep' ? prepOf(question) : answerOf(question),
    handle: null
  };

  const paint = () => {
    const label = mobileTimer.phase === 'intro' ? '阅读说明'
      : mobileTimer.phase === 'prep' ? '准备' : (question.type === 'read' || question.type === 'imitate' ? '朗读' : '答题');
    const m = Math.floor(mobileTimer.remaining / 60);
    const s = mobileTimer.remaining % 60;
    $('#sheetProgress').textContent = `${a.index + 1} / ${a.questions.length} · ${label} ${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
  };

  const advancePhase = () => {
    if (mobileTimer.phase === 'intro') {
      mobileTimer.phase = prepOf(question) > 0 ? 'prep' : 'answer';
      mobileTimer.remaining = mobileTimer.phase === 'prep' ? prepOf(question) : answerOf(question);
      paint();
      return;
    }
    if (mobileTimer.phase === 'prep') {
      mobileTimer.phase = 'answer';
      mobileTimer.remaining = answerOf(question);
      paint();
      autoSpeakIfNative(question);
      return;
    }
    stopMobileTimer();
    goQuestion(1);
  };

  paint();
  autoSpeakIfNative(question);
  mobileTimer.handle = setInterval(() => {
    if (!mobileTimer || mobileTimer.index !== state.answer?.index) {
      stopMobileTimer();
      return;
    }
    if (timerPaused) return;
    if (mobileTimer.remaining > 0) {
      mobileTimer.remaining--;
      paint();
      return;
    }
    advancePhase();
  }, 1000);
}

// 安卓壳子里可以直接调用原生语音识别；普通浏览器没有用户手势不能自动开麦。
function autoSpeakIfNative(question) {
  const bridge = nativeBridge();
  if (!bridge || !bridge.startSpeech) return;
  // 首次进答题页时顺手把离线模型解压、加载好，避免第一题干等。
  if (bridge.prepareSpeech) bridge.prepareSpeech();
  if (isChoice(question.type)) return;
  if ((currentAnswer()?.transcript || '').trim()) return;
  bridge.startSpeech();
}

function currentAnswer() {
  return state.answer?.answers[state.answer.index];
}

function renderQuestion() {
  const a = state.answer;
  if (!a) return;
  const q = a.questions[a.index];
  const ans = a.answers[a.index];
  const total = a.questions.length;
  $('#sheetProgress').textContent = `${a.index + 1} / ${total}`;

  const heading = questionHeading(q);
  const showQuestionText = !isRead(q.type) && !isTopic(q.type) && q.question && q.question !== heading;
  const section = q.sectionTitle && q.sectionTitle !== label(q.type) ? q.sectionTitle : '';
  const audioText = buildSpeechText(q);
  const hasAudio = Boolean(audioText);

  const html = `
    <div class="q-head">
      <span class="pill">${esc(label(q.type))}</span>
      <span class="small">${q.points} 分</span>
      ${section ? `<span class="small">${esc(section)}</span>` : ''}
    </div>
    <h3 class="q-title">${esc(heading)}</h3>
    ${showQuestionText ? `<div class="q-text">${esc(q.question)}</div>` : ''}
    ${q.questionZh && !isRead(q.type) ? `<div class="q-zh">${esc(q.questionZh)}</div>` : ''}
    ${q.imageUrl ? `
      <div class="image-wrap">
        <img src="${esc(q.imageUrl)}" alt="题目图片">
      </div>` : ''}
    ${hasAudio ? (isChoice(q.type) ? `
      <div class="player">
        <span class="small">听力材料会自动播放三遍，不能手动播放。</span>
      </div>` : `
      <div class="player">
        <button class="btn primary" data-action="play">播放听力</button>
        <select id="rateSelect" aria-label="语速">
          <option value="0.8"${state.rate === 0.8 ? ' selected' : ''}>0.8×</option>
          <option value="1"${state.rate === 1 ? ' selected' : ''}>1.0×</option>
          <option value="1.2"${state.rate === 1.2 ? ' selected' : ''}>1.2×</option>
        </select>
        <span class="small">可以反复播放</span>
      </div>`) : ''}
    ${isRead(q.type) && q.passage ? `<div class="passage">${esc(q.passage)}</div>` : ''}
    ${!isChoice(q.type) && !isRead(q.type) && q.question && q.type !== 'topic' && q.type !== 'describe'
      ? `<div class="q-text">${esc(q.question)}</div>` : ''}
    ${q.type === 'situational' ? `<div class="scenario"><div>${esc(q.scenarioEn || '')}</div><div class="small">${esc(q.scenarioZh || '')}</div></div>` : ''}
    ${(isTopic(q.type) && (q.prompts || []).length) ? `<ul class="prompt-list">${q.prompts.map((p) => `<li>${esc(p)}</li>`).join('')}</ul>` : ''}
    ${q.tips ? `<div class="q-tip">${esc(q.tips)}</div>` : ''}
    ${isChoice(q.type) ? `
      <div class="options">
        ${(q.options || []).map((opt, i) => `
          <button class="option ${ans.selectedIndex === i ? 'selected' : ''}" data-action="option" data-index="${i}">
            <span class="letter">${String.fromCharCode(65 + i)}</span>
            <span>${esc(opt)}</span>
          </button>`).join('')}
      </div>` : `
      <div class="transcript-wrap">
        <div class="status-line" id="answerStatus">${answerStatus(ans)}</div>
      </div>`}
  `;

  $('#sheetBody').innerHTML = html;

  // 听力题进入即自动播放三遍。
  const listening = a.questions[a.index];
  autoPlayListening(listening, `${a.key}-${a.index}`);
  const isLast = a.index >= total - 1;
  const footer = $('#sheetFooter');
  footer.className = 'sheet-footer answer-footer';
  footer.innerHTML = `
    <button class="round-btn" id="circleBtn" data-action="circle" type="button"></button>
    <span class="footer-grow"></span>
    <button class="btn ghost" data-action="settings" type="button">设置</button>
    ${isLast ? '<button class="btn primary" data-action="submit" type="button">提交</button>' : ''}`;
  paintCircle();

  startMobileTimer(a.questions[a.index]);
}

/* ---------------- 答题底栏：蓝色圆钮 + 做题设置 ---------------- */

const CIRCLE_ICONS = {
  mic: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 4.2a2.9 2.9 0 0 0-2.9 2.9v4.6a2.9 2.9 0 0 0 5.8 0V7.1A2.9 2.9 0 0 0 12 4.2Z"/><path d="M5.4 11.2a6.6 6.6 0 0 0 13.2 0"/><path d="M12 17.8V21"/></svg>',
  stop: '<svg viewBox="0 0 24 24" fill="currentColor"><rect x="7" y="7" width="10" height="10" rx="2.2"/></svg>',
  pause: '<svg viewBox="0 0 24 24" fill="currentColor"><rect x="7.2" y="6" width="3.4" height="12" rx="1.4"/><rect x="13.4" y="6" width="3.4" height="12" rx="1.4"/></svg>',
  play: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M8.2 5.6v12.8a1 1 0 0 0 1.53.85l9.1-6.4a1 1 0 0 0 0-1.7l-9.1-6.4a1 1 0 0 0-1.53.85Z"/></svg>'
};

// 和桌面端底栏的圆钮保持一致：选择题切暂停，口语题开头/收尾录音。
function paintCircle() {
  const btn = $('#circleBtn');
  if (!btn) return;
  const a = state.answer;
  const q = a ? a.questions[a.index] : null;
  if (!a || !q) {
    btn.style.display = 'none';
    return;
  }
  let icon;
  let label;
  let recording = false;
  if (isChoice(q.type)) {
    icon = timerPaused ? CIRCLE_ICONS.play : CIRCLE_ICONS.pause;
    label = timerPaused ? '继续计时' : '暂停计时';
  } else if (speechActive) {
    icon = CIRCLE_ICONS.stop;
    label = '停止录音';
    recording = true;
  } else {
    icon = CIRCLE_ICONS.mic;
    label = '开始录音';
  }
  btn.className = recording ? 'round-btn recording' : 'round-btn';
  btn.innerHTML = icon;
  btn.setAttribute('aria-label', label);
}

function circleTap() {
  const a = state.answer;
  const q = a ? a.questions[a.index] : null;
  if (!q) return;
  if (isChoice(q.type)) {
    timerPaused = !timerPaused;
    paintCircle();
    toast(timerPaused ? '已暂停计时' : '继续计时');
    return;
  }
  if (speechActive) {
    const bridge = nativeBridge();
    if (bridge && bridge.stopSpeech) bridge.stopSpeech();
    speechActive = false;
    paintCircle();
    return;
  }
  startSpeechInput();
}

function ensureSettingsPanel() {
  let panel = $('#sdSettingsPanel');
  if (panel) return panel;
  const mask = document.createElement('div');
  mask.id = 'sdSettingsMask';
  mask.className = 'settings-mask';
  mask.addEventListener('click', closeSettings);
  panel = document.createElement('div');
  panel.id = 'sdSettingsPanel';
  panel.className = 'settings-panel';
  panel.innerHTML = `
    <p class="settings-title">做题设置</p>
    <div class="settings-row">
      <button class="btn ghost" data-action="prev" type="button">上一题</button>
      <button class="btn ghost" data-action="next" type="button">下一题</button>
    </div>`;
  // 挂在答题页内部而不是 body：跨容器层叠容易和 #sheet 抢 z-index。
  const host = $('#sheet') || document.body;
  host.appendChild(mask);
  host.appendChild(panel);
  return panel;
}

function openSettings() {
  const panel = ensureSettingsPanel();
  const a = state.answer;
  const total = a ? a.questions.length : 0;
  const prev = panel.querySelector('[data-action="prev"]');
  const next = panel.querySelector('[data-action="next"]');
  if (prev) prev.disabled = !a || a.index <= 0;
  if (next) next.disabled = !a || a.index >= total - 1;
  const mask = $('#sdSettingsMask');
  if (mask) mask.classList.add('open');
  panel.classList.add('open');
}

function closeSettings() {
  const mask = $('#sdSettingsMask');
  const panel = $('#sdSettingsPanel');
  if (mask) mask.classList.remove('open');
  if (panel) panel.classList.remove('open');
}

function handleAnswerAction(el) {
  const action = el.dataset.action;
  if (action === 'prev') {
    closeSettings();
    goQuestion(-1);
  } else if (action === 'next') {
    closeSettings();
    goQuestion(1);
  } else if (action === 'submit') {
    submitAnswer();
  } else if (action === 'settings') {
    openSettings();
  } else if (action === 'circle') {
    circleTap();
  } else if (action === 'close-result') {
    closeSheet();
  }
}

function answerStatus(ans) {
  // 识别文本只用于评分，不展示给学生。
  if ((ans.transcript || '').trim()) return '已录音，可以重录。';
  const bridge = nativeBridge();
  return bridge && bridge.startSpeech ? '正在自动录音，点左下角圆钮可停止或重录。' : '点左下角圆钮开始录音。';
}

function questionHeading(q) {
  // 模仿朗读要直接把要读的句子显示出来。
  if (q.type === 'imitate' && q.question) return q.question;
  if (isRead(q.type)) return q.title || label(q.type);
  if (isTopic(q.type)) return q.topic || q.question || label(q.type);
  return q.question || label(q.type);
}

function prepareScript(script) {
  if (!script) return '';
  return script.replace(/\r/g, '').split('\n')
    .map((line) => line.trim().replace(/^[A-Za-z]{1,3}\s*:\s*/, ''))
    .filter(Boolean)
    .join('  ');
}

function buildSpeechText(q) {
  const script = prepareScript(q.script);
  if (q.type === 'read' || q.type === 'imitate') return q.passage || script || '';
  if (q.type === 'picture' || q.type === 'dialogue' || q.type === 'passage') return script;
  if (q.type === 'situational') return `${q.scenarioEn || ''} ${q.question || ''}`.trim();
  if (q.type === 'topic' || q.type === 'describe') return `${q.topic || ''}. ${(q.prompts || []).join(' ')}`.trim();
  return `${script} ${q.question || ''}`.trim();
}

/* 安卓用注入的 JavascriptInterface，iOS 用 WKWebView 的 messageHandler，接口保持一致。 */
function nativeBridge() {
  if (window.ShengdongNative) return window.ShengdongNative;
  const handler = window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.shengdong;
  if (!handler) return null;
  const post = (payload) => handler.postMessage(payload);
  return {
    platform: () => 'ios',
    role: () => 'student',
    speak: (text, rate) => post({ action: 'speak', text, rate }),
    stopSpeak: () => post({ action: 'stopSpeak' }),
    startSpeech: () => post({ action: 'startSpeech' }),
    stopSpeech: () => post({ action: 'stopSpeech' }),
    prepareSpeech: () => post({ action: 'prepareSpeech' }),
    openServerSettings: () => post({ action: 'settings' })
  };
}

function stopSpeaking() {
  const bridge = nativeBridge();
  if (bridge && bridge.stopSpeak) bridge.stopSpeak();
  if ('speechSynthesis' in window) window.speechSynthesis.cancel();
}

const autoPlayed = new Set();

function speakOnce(text, rate) {
  return new Promise((resolve) => {
    const bridge = nativeBridge();
    if (bridge && bridge.speak) {
      bridge.speak(text, rate || 1);
      // 原生桥没有结束回调，按词数估时长。
      const words = (text.match(/[A-Za-z][A-Za-z']*/g) || []).length;
      setTimeout(resolve, Math.max(2500, words / 2.2 * 1000 + 800));
      return;
    }
    if (!('speechSynthesis' in window)) {
      resolve();
      return;
    }
    window.speechSynthesis.cancel();
    const utter = new SpeechSynthesisUtterance(text);
    utter.lang = 'en-US';
    utter.rate = rate || 1;
    const voice = window.speechSynthesis.getVoices().find((v) => /^en/i.test(v.lang));
    if (voice) utter.voice = voice;
    utter.onend = () => resolve();
    utter.onerror = () => resolve();
    window.speechSynthesis.speak(utter);
  });
}

async function autoPlayListening(q, key) {
  if (!q || !isChoice(q.type) || autoPlayed.has(key)) return;
  const text = buildSpeechText(q);
  if (!text) return;
  autoPlayed.add(key);
  for (let round = 0; round < 3; round++) {
    await speakOnce(text, state.rate);
    if (round < 2) await new Promise((r) => setTimeout(r, 700));
  }
}

function speak(text, rate) {
  if (!text) return;
  const bridge = nativeBridge();
  if (bridge && bridge.speak) {
    bridge.speak(text, rate || 1);
    toast('正在朗读…');
    return;
  }
  if (!('speechSynthesis' in window)) {
    toast('当前浏览器不支持语音播放，请阅读文字材料。');
    return;
  }
  window.speechSynthesis.cancel();
  const utter = new SpeechSynthesisUtterance(text);
  utter.lang = 'en-US';
  utter.rate = rate || 1;
  const voice = window.speechSynthesis.getVoices().find((v) => /^en/i.test(v.lang));
  if (voice) utter.voice = voice;
  window.speechSynthesis.speak(utter);
}

function appendTranscript(text) {
  const ans = currentAnswer();
  if (!ans || !text) return;
  ans.transcript = ((ans.transcript || '') + ' ' + text).trim();
  const statusEl = $('#answerStatus');
  if (statusEl) statusEl.textContent = answerStatus(ans);
  saveDraft();
  // 说完自动下一题。
  const from = state.answer ? state.answer.index : -1;
  setTimeout(() => {
    if (state.answer && state.answer.index === from) goQuestion(1);
  }, 800);
}

/* 安卓 App 通过原生语音识别回调这两个方法。 */
window.__sdSpeechResult = (text) => {
  speechActive = false;
  paintCircle();
  appendTranscript(text);
  toast('已录音，可以重录。');
};
window.__sdSpeechError = (message) => {
  speechActive = false;
  paintCircle();
  const text = message || '语音识别没有成功，请重新录音。';
  // 先写状态行：toast 只是闪一下，状态行才是学生真正看得到的。
  const statusEl = $('#answerStatus');
  if (statusEl) statusEl.textContent = text;
  console.log('sdSpeechError: ' + text);
  toast(text);
};
/* 原生侧的准备进度，例如首次加载离线模型。 */
window.__sdSpeechState = (message) => {
  speechActive = true;
  paintCircle();
  if (message) {
    const statusEl = $('#answerStatus');
    if (statusEl) statusEl.textContent = message;
  }
};

function startSpeechInput() {
  const bridge = nativeBridge();
  if (bridge && bridge.startSpeech) {
    toast('请开始说英语…');
    bridge.startSpeech();
    return;
  }
  const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
  if (!Recognition) {
    toast('当前浏览器不支持语音输入，请直接输入英文。');
    return;
  }
  try {
    const rec = new Recognition();
    rec.lang = 'en-US';
    rec.interimResults = false;
    rec.maxAlternatives = 1;
    rec.onresult = (event) => appendTranscript(event.results[0][0].transcript);
    rec.onerror = () => toast('语音识别没有成功，请直接输入。');
    rec.start();
    toast('请开始说英语...');
  } catch {
    toast('语音输入启动失败，请直接输入。');
  }
}

function goQuestion(delta) {
  const a = state.answer;
  if (!a) return;
  saveDraft();
  // 上一题可能还在录音，先停掉，否则新一题的 startSpeech 会被原生侧的运行态挡掉。
  const bridge = nativeBridge();
  if (bridge && bridge.stopSpeech) bridge.stopSpeech();
  speechActive = false;
  closeSettings();
  a.index = Math.max(0, Math.min(a.questions.length - 1, a.index + delta));
  renderQuestion();
  $('#sheetBody').scrollTop = 0;
}

function collectAnswers() {
  return state.answer.answers.map((ans) => {
    const q = state.answer.questions.find((item) => item.id === ans.questionId);
    const transcript = (ans.transcript || '').trim();
    let duration = ans.durationMs || 0;
    if (!isChoice(q.type) && duration <= 0 && transcript) {
      const words = (transcript.match(/[A-Za-z][A-Za-z']*/g) || []).length;
      duration = Math.round(Math.min(120000, Math.max(2500, words / 110 * 60000)));
    }
    return {
      questionId: ans.questionId,
      selectedIndex: isChoice(q.type) ? ans.selectedIndex : null,
      transcript: isChoice(q.type) ? null : transcript,
      durationMs: isChoice(q.type) ? 0 : duration,
      levels: [],
      confidence: 0
    };
  });
}

async function submitAnswer() {
  const a = state.answer;
  if (!a) return;
  const missing = a.answers.filter((ans, i) => {
    const q = a.questions[i];
    return isChoice(q.type) ? ans.selectedIndex === null : !(ans.transcript || '').trim();
  });
  const message = missing.length
    ? `还有 ${missing.length} 题没有作答，仍要提交吗？`
    : '提交后不能修改，确定提交吗？';
  if (!window.confirm(message)) return;

  const button = $('[data-action="submit"]');
  if (button) { button.disabled = true; button.textContent = '正在评分...'; }
  try {
    const result = await a.onSubmit(collectAnswers());
    a.submitted = true;
    clearDraft(a.key);
    showResult(result);
    if (state.tab === 'homework') renderHomework().catch(() => {});
    if (state.tab === 'practice') renderPractice().catch(() => {});
    state.report = null;
  } catch (ex) {
    toast(ex.message);
    if (button) { button.disabled = false; button.textContent = '提交'; }
  }
}

/* ---------------- 成绩 ---------------- */

function showResult(result) {
  state.sheetMode = 'result';
  $('#sheet').classList.remove('hidden');
  $('#sheetTitle').textContent = '成绩报告';
  $('#sheetSubtitle').textContent = `${result.homeworkTitle || ''} · ${result.className || ''}`;
  const percent = result.maxScore > 0 ? result.totalScore / result.maxScore * 100 : 0;
  $('#sheetProgress').textContent = percent.toFixed(1) + '%';

  const items = (result.items || []).map((item) => `
    <div class="result-item">
      <div class="top">
        <b>${esc(label(item.type))} · ${esc(item.question)}</b>
        <span class="score-tag ${item.score / Math.max(1, item.maxScore) < 0.6 ? 'low' : ''}">${item.score} / ${item.maxScore}</span>
      </div>
      
      <div class="fb">
        ${(item.feedback || []).map((f) => `<div>${esc(f)}</div>`).join('')}
        ${item.sampleAnswer ? `<div style="color:var(--green);margin-top:6px">参考：${esc(item.sampleAnswer)}</div>` : ''}
      </div>
    </div>`).join('');

  $('#sheetBody').innerHTML = `
    <div class="result-hero">
      <div class="score">${result.totalScore}<small> / ${result.maxScore}</small></div>
      <p>${esc(result.homeworkTitle || '')} · ${esc(result.className || '')}${result.late ? ' · 迟交' : ''}</p>
    </div>
    <div class="result-items">${items}</div>`;

  $('#sheetFooter').className = 'sheet-footer';
  $('#sheetFooter').innerHTML = '<button class="btn primary" data-action="close-result">完成</button>';
}

function closeSheet() {
  if (state.sheetMode === 'answer' && state.answer && !state.answer.submitted) {
    const hasWork = state.answer.answers.some((a) => a.selectedIndex !== null || (a.transcript || '').trim());
    if (hasWork && !window.confirm('退出后已填写的内容会保存在本机，下次可以继续。确定退出吗？')) return;
  }
  saveDraft();
  $('#sheet').classList.add('hidden');
  stopMobileTimer();
  state.answer = null;
  state.sheetMode = 'idle';
  stopSpeaking();
}

/* ---------------- 事件 ---------------- */

function bindEvents() {
  $$('#authTabs button').forEach((button) => {
    button.addEventListener('click', () => setAuthMode(button.dataset.mode));
  });
  $('#authButton').addEventListener('click', submitAuth);
  $('#passwordInput').addEventListener('keydown', (e) => { if (e.key === 'Enter') submitAuth(); });

  $$('.tabbar button').forEach((button) => {
    button.addEventListener('click', () => switchTab(button.dataset.tab));
  });
  $('#userChip').addEventListener('click', () => switchTab('me'));
  $('#sheetClose').addEventListener('click', closeSheet);

  $('#view').addEventListener('click', async (e) => {
    const themeBtn = e.target.closest('[data-theme-choice]');
    if (themeBtn) { setTheme(themeBtn.dataset.themeChoice); return; }

    const el = e.target.closest('[data-action]');
    if (!el) return;
    const action = el.dataset.action;
    try {
      if (action === 'open-homework') await openHomework(Number(el.dataset.id));
      else if (action === 'create-class') {
        const input = $('#className');
        const name = input ? input.value.trim() : '';
        if (!name) { toast('请输入班级名称'); return; }
        el.disabled = true;
        try {
          const created = await api('/classes', { method: 'POST', body: { name } });
          toast(`班级已创建，邀请码 ${created.joinCode}`);
          await renderTeacherClasses();
        } finally { el.disabled = false; }
      } else if (action === 'class-students') await showClassStudents(Number(el.dataset.id));
      else if (action === 'back-classes') await switchTab('classes');
      else if (action === 'create-homework') {
        const classId = Number($('#hwClass')?.value || 0);
        const paperId = $('#hwPaper')?.value || '';
        const title = $('#hwTitle')?.value.trim() || '';
        const days = Number($('#hwDays')?.value || 7);
        if (!classId) { toast('请先创建班级'); return; }
        if (!paperId) { toast('请选择试卷'); return; }
        if (!title) { toast('请填写作业标题'); return; }
        const ids = (state.questions || []).filter((q) => q.paperId === paperId).map((q) => q.id);
        if (!ids.length) { toast('这份试卷没有题目'); return; }
        el.disabled = true;
        try {
          await api('/homework', {
            method: 'POST',
            body: {
              classId,
              title,
              dueAt: new Date(Date.now() + days * 86400000).toISOString(),
              questionIds: ids
            }
          });
          toast('作业已发布');
          await renderTeacherHomework();
        } finally { el.disabled = false; }
      } else if (action === 'start-paper') await startPractice(el.dataset.paper, null);
      else if (action === 'start-type') await startPractice(null, el.dataset.type);
      else if (action === 'mistake-cat') {
        state.mistakeCategory = el.dataset.cat;
        await renderMistakes();
      } else if (action === 'open-result') {
        const item = state.report?.submissions?.[Number(el.dataset.index)];
        if (item) showResult(item);
      } else if (action === 'logout') {
        if (window.confirm('确定退出登录吗？')) signOut();
      }
    } catch (ex) {
      toast(ex.message);
    }
  });

  $('#view').addEventListener('change', async (e) => {
    if (e.target.id === 'analysisPick') {
      try {
        await renderTeacherAnalysis(Number(e.target.value));
      } catch (ex) {
        toast(ex.message);
      }
    }
  });

  $('#sheetBody').addEventListener('click', (e) => {
    const el = e.target.closest('[data-action]');
    if (!el) return;
    const action = el.dataset.action;
    const ans = currentAnswer();

    if (action === 'option' && ans) {
      ans.selectedIndex = Number(el.dataset.index);
      $$('.option', $('#sheetBody')).forEach((o) => o.classList.toggle('selected', Number(o.dataset.index) === ans.selectedIndex));
      saveDraft();
      // 点完选项自动下一题（最后一题不动）。
      const from = state.answer.index;
      setTimeout(() => {
        if (state.answer && state.answer.index === from) goQuestion(1);
      }, 350);
    } else if (action === 'play') {
      speak(buildSpeechText(state.answer.questions[state.answer.index]), state.rate);
    } else if (action === 'speech') {
      startSpeechInput();
    } else if (action === 'clear' && ans) {
      ans.transcript = '';
      const input = $('#transcriptInput');
      if (input) input.value = '';
      const status = $('#answerStatus');
      if (status) status.textContent = answerStatus(ans);
      saveDraft();
    }
  });

  $('#sheetBody').addEventListener('change', (e) => {
    if (e.target.id === 'rateSelect') {
      state.rate = Number(e.target.value) || 1;
      localStorage.setItem('sd_rate', String(state.rate));
    }
  });

  $('#sheetBody').addEventListener('input', (e) => {
    if (e.target.id === 'transcriptInput') {
      const ans = currentAnswer();
      if (!ans) return;
      ans.transcript = e.target.value;
      const status = $('#answerStatus');
      if (status) status.textContent = answerStatus(ans);
      clearTimeout(state.draftTimer);
      state.draftTimer = setTimeout(saveDraft, 400);
    }
  });

  // 委托到 document：底栏每次渲染都会重建按钮，绑在容器上容易被旧节点带走。
  // 设置面板挂在 body 上，也一并由这里处理。
  document.addEventListener('click', (e) => {
    const el = e.target.closest('[data-action]');
    if (!el) return;
    if (!el.closest('#sheetFooter') && !el.closest('#sdSettingsPanel')) return;
    handleAnswerAction(el);
  });

  document.addEventListener('visibilitychange', () => {
    if (document.hidden) saveDraft();
  });
  window.addEventListener('beforeunload', saveDraft);
}

/* ---------------- 启动 ---------------- */

function formatDate(value) {
  if (!value) return '';
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return String(value);
  const pad = (n) => String(n).padStart(2, '0');
  return `${d.getMonth() + 1}月${d.getDate()}日 ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

async function boot() {
  applyTheme();
  $('#serverLabel').textContent = location.origin;
  if (IS_TEACHER) {
    document.title = '声动教师 · 班级作业学情';
    const brand = $('#loginBrand');
    if (brand) brand.textContent = '声动教师';
    const sub = $('#loginSub');
    if (sub) sub.textContent = '班级 · 作业 · 学情';
  } else {
    const sub = $('#loginSub');
    if (sub) sub.textContent = '英语听说练习 · 学生端';
  }

  const changeServer = $('#serverChange');
  const bridge = nativeBridge();
  const apkLink = $('#apkLink');
  if (apkLink) {
    apkLink.href = IS_TEACHER ? '/app/shengdong-teacher.apk' : '/app/shengdong-student.apk';
    apkLink.textContent = IS_TEACHER ? '下载安卓教师端 App' : '下载安卓学生端 App（语音更稳定）';
    if (!bridge && /Android/i.test(navigator.userAgent)) apkLink.classList.remove('hidden');
  }
  const iosHint = $('#iosHint');
  if (iosHint && !IS_TEACHER && !bridge && /iPhone|iPad|iPod/i.test(navigator.userAgent)) {
    iosHint.classList.remove('hidden');
  }
  if (changeServer && bridge && bridge.openServerSettings) {
    changeServer.classList.remove('hidden');
    changeServer.addEventListener('click', (event) => {
      event.preventDefault();
      bridge.openServerSettings();
    });
  }
  bindEvents();
  setAuthMode('login');

  if ('serviceWorker' in navigator && (location.protocol === 'https:' || ['localhost', '127.0.0.1'].includes(location.hostname))) {
    navigator.serviceWorker.register('sw.js').catch(() => {});
  }

  if (!state.token) return;
  try {
    await enterApp();
  } catch {
    signOut(true);
  }
}

boot();
