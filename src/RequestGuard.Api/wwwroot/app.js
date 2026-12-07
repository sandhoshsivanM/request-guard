'use strict';

const $ = id => document.getElementById(id);
const percent = (value, digits = 1) => `${(value * 100).toFixed(digits)}%`;

function el(tag, options = {}, ...children) {
  const node = document.createElement(tag);
  if (options.className) node.className = options.className;
  if (options.text !== undefined) node.textContent = options.text; // textContent: user input is never parsed as HTML
  for (const child of children) node.append(child);
  return node;
}

function setStatus(message, isError = false) {
  const status = $('status');
  status.hidden = !message;
  status.textContent = message || '';
  status.className = isError ? 'status error' : 'status';
}

async function readProblem(response) {
  try {
    const problem = await response.json();
    const fieldErrors = problem.errors ? Object.entries(problem.errors).map(([k, v]) => `${k}: ${v.join(' ')}`).join(' ') : '';
    return [problem.title, problem.detail, fieldErrors].filter(Boolean).join(' ');
  } catch {
    return `The server answered ${response.status}.`;
  }
}

function currentRequest() {
  return { method: $('method').value, path: $('path').value.trim(), query: $('query').value.trim(), body: $('body').value.trim() };
}

function fillForm(example, chip) {
  $('method').value = example.method === 'GET' ? 'GET' : 'POST';
  $('path').value = example.path;
  $('query').value = example.query;
  $('body').value = example.body;
  document.querySelectorAll('.chip').forEach(c => c.setAttribute('aria-pressed', String(c === chip)));
  $('shop-result').hidden = true;
  score();
}

function showResult(result) {
  $('result').hidden = false;
  const verdict = $('verdict');
  verdict.textContent = result.isAttack ? 'Attack' : 'Normal';
  verdict.className = `verdict ${result.isAttack ? 'attack' : 'normal'}`;
  const reason = result.modelSaysAttack && result.rulesSayAttack ? 'Flagged by the model and by a signature rule.'
    : result.modelSaysAttack ? 'Flagged by the model. No signature rule matched, so a rule list alone would have missed it.'
    : result.rulesSayAttack ? 'Flagged by a signature rule. The model alone scored it below the threshold.'
    : 'Neither the model nor the signature rules flagged it.';
  $('verdict-text').textContent = `The model gives this request a ${percent(result.probability)} chance of being an attack. ${reason}`;

  $('meter-fill').style.width = percent(result.probability, 2);
  $('meter-tick').style.left = percent(result.threshold, 2);
  $('meter-threshold').textContent = `flagged from ${percent(result.threshold)}`;
  $('meter').setAttribute('aria-label', `Attack score ${percent(result.probability)}. Requests are flagged from ${percent(result.threshold)}.`);
  $('result-meta').textContent = `Scored in ${result.scoringMilliseconds.toFixed(2)} ms on the server. Model ${result.modelVersion}.`;

  const rows = $('parameters');
  rows.replaceChildren();
  const largest = Math.max(...result.parameters.map(p => p.effect), 0.0001);
  for (const p of result.parameters) {
    const bar = el('span', { className: 'effect-bar' });
    bar.style.width = `${Math.max(0, p.effect) / largest * 100}%`;
    const points = p.effect * 100;
    rows.append(el('tr', {},
      el('td', { text: `${p.name} (${p.where})` }),
      el('td', { className: 'value', text: p.value || '(empty)' }),
      el('td', { className: 'num', text: `${points >= 0 ? '+' : ''}${points.toFixed(1)} points` }),
      el('td', { className: 'bar-cell' }, bar)));
  }
  $('parameters-block').hidden = result.parameters.length === 0;
}

async function score() {
  const request = currentRequest();
  if (!request.path) { setStatus('Enter a path, for example /tienda1/index.jsp.', true); return; }
  setStatus('Scoring…');
  try {
    const response = await fetch('/api/score', {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(request),
    });
    if (!response.ok) { setStatus(await readProblem(response), true); return; }
    showResult(await response.json());
    setStatus('');
  } catch {
    setStatus('Could not reach the server. Check your connection and try again.', true);
  }
}

async function sendToShop() {
  const request = currentRequest();
  if (!request.path.startsWith('/tienda1')) {
    setStatus('The protected shop lives under /tienda1. Use a path that starts with /tienda1.', true);
    return;
  }
  setStatus('Sending to the shop…');
  try {
    const url = request.path + (request.query ? `?${request.query}` : '');
    const options = { method: request.method };
    if (request.method !== 'GET') {
      options.headers = { 'Content-Type': 'application/x-www-form-urlencoded' };
      options.body = request.body;
    }
    const response = await fetch(url, options);
    const scoreHeader = response.headers.get('X-RequestGuard-Score');
    const text = $('shop-text');
    text.replaceChildren();
    if (response.status === 403) {
      text.append(el('span', { className: 'verdict blocked', text: 'Blocked, HTTP 403' }),
        ` The middleware stopped the request before the shop saw it (score ${percent(Number(scoreHeader))}).`);
    } else if (response.ok) {
      text.append(el('span', { className: 'verdict normal', text: 'Let through, HTTP 200' }),
        ` The middleware scored it ${percent(Number(scoreHeader))} and passed it to the shop.`);
    } else {
      text.append(await readProblem(response));
    }
    $('shop-result').hidden = false;
    setStatus('');
  } catch {
    setStatus('Could not reach the server. Check your connection and try again.', true);
  }
}

function tile(value, label, note) {
  return el('div', { className: 'tile' },
    el('span', { className: 'tile-value', text: value }),
    el('span', { className: 'tile-label', text: label }),
    el('span', { className: 'tile-note', text: note }));
}

function comparisonRow(name, point, shipped) {
  const cell = value => el('td', { className: 'num', text: value });
  const row = el('tr', {}, el('td', { text: name }),
    cell(point ? percent(point.recall) : '0.0%'),
    cell(point ? percent(point.falsePositiveRate) : '0.0%'),
    cell(point && point.recall > 0 ? percent(point.precision) : 'none flagged'),
    cell(percent(point ? point.accuracy : shipped)));
  if (shipped === true) row.className = 'shipped';
  return row;
}

async function loadModelInfo() {
  const response = await fetch('/api/model-info');
  if (!response.ok) throw new Error('model-info');
  const { report, guard } = await response.json();
  const data = report.data;

  $('quality-intro').textContent =
    `Measured on ${data.test.toLocaleString('en')} distinct requests held back from training ` +
    `(${data.testAttacks.toLocaleString('en')} attacks, ${data.testNormal.toLocaleString('en')} normal). ` +
    `${percent(data.duplicateShare, 0)} of the raw rows were copies of another row, so the data was reduced to distinct requests before splitting; otherwise the test would have contained requests the model had already seen.`;

  $('tiles').replaceChildren(
    tile(percent(report.combined.recall), 'Attacks caught', `of ${data.testAttacks.toLocaleString('en')} held-out attacks`),
    tile(percent(report.combined.falsePositiveRate), 'Normal requests wrongly flagged', `of ${data.testNormal.toLocaleString('en')} held-out normal requests`),
    tile(percent(report.combined.precision), 'Flags that were right', 'precision'),
    tile(report.testAuc.toFixed(3), 'ROC AUC of the model', '1.0 is perfect, 0.5 is guessing'));

  $('comparison').replaceChildren(
    comparisonRow('Model plus rules (what the middleware runs)', report.combined, true),
    comparisonRow(`ML.NET model alone (${report.trainer})`, report.model),
    comparisonRow('Hand-written rules, no ML', report.rules),
    comparisonRow('Always answer "normal"', null, report.alwaysNormalAccuracy));

  $('tradeoff').replaceChildren(...report.tradeOff.map(point => el('tr', {},
    el('td', { className: 'num', text: point.threshold.toFixed(2) }),
    el('td', { className: 'num', text: percent(point.recall) }),
    el('td', { className: 'num', text: percent(point.falsePositiveRate) }),
    el('td', { className: 'num', text: percent(point.precision) }))));

  $('footer-model').textContent =
    `Model ${report.modelVersion}, threshold ${report.threshold.toFixed(3)}. The middleware runs in ${guard.mode.toLowerCase()} mode on ${guard.pathPrefix}.`;
}

async function loadExamples() {
  const response = await fetch('/api/examples');
  if (!response.ok) throw new Error('examples');
  const examples = await response.json();
  const counters = { normal: 0, attack: 0 };
  for (const example of examples) {
    const kind = example.isAttack ? 'attack' : 'normal';
    const page = example.path.split('/').pop() || example.path;
    const chip = el('button', { className: 'chip', text: `${++counters[kind]}. ${page}` });
    chip.type = 'button';
    chip.setAttribute('aria-pressed', 'false');
    chip.id = `${kind}-${counters[kind]}`;
    chip.addEventListener('click', () => fillForm(example, chip));
    $(`${kind}-examples`).append(chip);
  }
}

$('request-form').addEventListener('submit', event => { event.preventDefault(); score(); });
$('send-button').addEventListener('click', sendToShop);
Promise.all([loadModelInfo(), loadExamples()])
  .then(() => {
    // A link such as /?example=attack-1 opens the page with that example already scored.
    const wanted = new URLSearchParams(location.search).get('example');
    if (wanted && /^(normal|attack)-\d+$/.test(wanted)) document.getElementById(wanted)?.click();
  })
  .catch(() => setStatus('Could not load the model details. Reload the page to try again.', true));
