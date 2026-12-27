// Read only the selected standard Gamepad. No device IDs or samples leave this tab.
(() => {
  const panel = document.getElementById('pad-test');
  if (!panel) return;
  const fa = document.documentElement.lang === 'fa';
  const t = (en, persian) => fa ? persian : en;
  const find = id => document.getElementById(id);
  const pick = find('pad-choice'), status = find('pad-status'), action = find('measure');
  const answer = find('result'), keys = find('pad-keys'), progress = find('sample-progress');
  const names = ['× / A', '○ / B', '□ / X', '△ / Y', 'L1', 'R1', 'L2', 'R2',
                 'Create', 'Options', 'L3', 'R3', '↑', '↓', '←', '→', 'PS'];
  const buttons = names.map(name => {
    const key = document.createElement('span');
    key.textContent = name;
    keys.append(key);
    return key;
  });
  const sides = ['left', 'right'].map(side => ({
    dot: find(side + '-dot'), axes: find(side + '-axes'),
    bar: find(side + '-bar'), value: find(side + '-value')
  }));
  const put = (node, text) => { if (node.textContent !== text) node.textContent = text; };
  let signature = null, selected = '', sample = null, timer;
  function reset() {
    sample = null;
    answer.textContent = '';
    action.disabled = true;
    progress.value = 0;
    progress.hidden = true;
    for (const key of buttons) key.classList.remove('down');
    for (const side of sides) {
      side.dot.style.transform = '';
      side.bar.style.width = '0%';
      side.axes.textContent = 'X —   Y —';
      side.value.textContent = '—';
    }
  }
  function updateList(pads) {
    const next = JSON.stringify(pads.map(p => [p.index, p.id, p.mapping]));
    if (signature === next) return;
    signature = next;
    const last = pick.value;
    pick.replaceChildren();
    for (const pad of pads) {
      pick.add(new Option((pad.index + 1) + ' · ' + pad.id, String(pad.index)));
    }
    if (pads.some(p => String(p.index) === last)) pick.value = last;
    pick.hidden = !pads.length;
    selected = '';
    reset();
  }
  function refresh() {
    if (document.hidden) return;
    let pads;
    try {
      pads = Array.from(navigator.getGamepads()).filter(p => p && p.connected);
    } catch {
      reset();
      pick.hidden = true;
      panel.classList.remove('live');
      status.textContent = t('Gamepad access unavailable. Try this page directly in a current desktop browser over HTTPS.',
        'مرورگر به دسته دسترسی ندارد. صفحه را مستقیم با HTTPS در مرورگر به‌روز رایانه باز کنید.');
      return;
    }
    updateList(pads);
    const pad = pads.find(p => String(p.index) === pick.value);
    const valid = pad && pad.mapping === 'standard' && pad.axes.length >= 4 && pad.buttons.length >= 16;
    panel.classList.toggle('live', Boolean(valid));
    if (!valid) {
      put(status, pad ? t('Non-standard layout. Try another device or browser.', 'چیدمان استاندارد شناسایی نشد. دسته یا مرورگر دیگری را امتحان کنید.')
        : t('Press a button on your controller', 'یکی از دکمه‌های دسته را فشار دهید'));
    } else {
      if (selected !== pick.value) {
        reset();
        selected = pick.value;
        action.disabled = false;
      }
      put(status, t('Reading live input', 'نمایش زندهٔ ورودی‌ها'));
      const radii = sides.map((side, i) => {
        const x = pad.axes[i * 2], y = pad.axes[i * 2 + 1];
        const level = Math.round(pad.buttons[6 + i].value * 100) + '%';
        side.dot.style.transform = 'translate(' + x * 50 + '%, ' + y * 50 + '%)';
        put(side.axes, 'X ' + x.toFixed(3) + '   Y ' + y.toFixed(3));
        side.bar.style.width = level;
        put(side.value, level);
        return Math.hypot(x, y);
      });
      buttons.forEach((key, i) => {
        key.hidden = !pad.buttons[i];
        key.classList.toggle('down', Boolean(pad.buttons[i]?.pressed));
      });
      if (sample) {
        const now = performance.now();
        sample.count++;
        radii.forEach((v,i) => { sample.sum[i] += v; sample.max[i] = Math.max(sample.max[i], v); });
        progress.value = now - sample.start;
        if (progress.value >= progress.max) {
          const pct = v => v.toLocaleString(fa ? 'fa-IR' : 'en-US', {style:'percent', minimumFractionDigits:1, maximumFractionDigits:1});
          const labels = [t('Left', 'چپ'), t('Right', 'راست')];
          answer.textContent = labels.map((label, i) => label + ' · ' + t('mean ', 'میانگین ') +
            pct(sample.sum[i] / sample.count) + t(', peak ', '، بیشینه ') + pct(sample.max[i])).join('\n');
          progress.hidden = true;
          action.disabled = false;
          sample = null;
        }
      }
    }
    timer = setTimeout(refresh, valid ? 32 : 350);
  }
  function reconnect() {
    clearTimeout(timer);
    signature = null;
    reset();
    refresh();
  }
  action.addEventListener('click', () => {
    action.disabled = true;
    answer.textContent = t('Hands off both sticks for 3 seconds…', 'سه ثانیه به استیک‌ها دست نزنید…');
    progress.value = 0;
    progress.hidden = false;
    sample = {start:performance.now(), count:0, sum:[0,0], max:[0,0]};
  });
  pick.addEventListener('change', reconnect);
  document.addEventListener('visibilitychange', reconnect);
  window.addEventListener('gamepadconnected', reconnect);
  window.addEventListener('gamepaddisconnected', reconnect);
  refresh();
})();
