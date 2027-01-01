// Loaded inside the verified 0.8.6 module, before its first config request.
// Keep the existing panel session, renderers, polling and confirmation dialogs.
{
  const bots = $('page-loadout'), maps = $('page-maps');
  const server = $('page-settings');
  const button = (label, run, id) => {
    const node = el('button', label, 'button secondary');
    node.type = 'button';
    if (id) node.id = id;
    node.addEventListener('click', run);
    return node;
  };
  const go = key => window.chrome.webview.postMessage('page:' + key);
  const live = () => state?.online === true;
  const locked = () => !config || !state || working || !!state.busy;
  const put = (node, text) => { if (node.textContent !== text) node.textContent = text; };

  // Client resources have a dedicated destination. Procon belongs to the host.
  titles.materials = '自定义材质';
  const materialPage = el('section', undefined, 'page hidden');
  materialPage.id = 'page-materials';
  materialPage.append(document.querySelector('.client-card'));
  $('page-sound').after(materialPage);
  const materialNav = button(titles.materials, () => showPage('materials'));
  materialNav.className = 'nav';
  materialNav.dataset.page = 'materials';
  $('primary-navigation').append(materialNav);
  document.querySelector('.control-buttons').append($('procon'));
  document.querySelector('.roster-toolbar .header-actions').prepend(
    button('人机设置', () => go('loadout'), 'manage-bots'));
  document.querySelector('#page-settings h2').textContent = '服务器与对局规则';

  // Keep each original editor and its handlers, but move ownership to one page.
  const grid = document.querySelector('.bot-settings-grid');
  const fill = $('fill-card');
  const damage = $('damage-heading').closest('article');
  const weapons = $('weapon-groups').closest('article');
  const vehicles = $('loadout-vehicles').closest('article');
  const oldBar = $('loadout-message').closest('.save-bar');
  const nav = el('nav', undefined, 'ba-jump');
  nav.setAttribute('aria-label', '定位人机设置');
  const quantity = el('article', undefined, 'card ba-quantity');
  quantity.id = 'ba-count';
  quantity.innerHTML = `
    <div class="section-heading"><h2>人数与分队</h2><span class="pill" id="ba-live-count"></span></div>
    <fieldset id="ba-modes"><legend class="sr-only">人数模式</legend>
      <label><input type="radio" name="ba-mode" value="fixed"><span>固定人数</span></label>
      <label><input type="radio" name="ba-mode" value="auto"><span>自动补位</span></label>
      <label><input type="radio" name="ba-mode" value="teams"><span>按队分配</span></label>
    </fieldset>
    <div id="ba-fill"></div>
    <div class="ba-initial"><div id="ba-count-field"></div><button type="button" id="ba-clear" class="button secondary">清零</button>
      <p id="ba-count-hint" class="muted"></p></div>
    <p id="ba-plan" role="status"></p>`;
  const behavior = el('article', undefined, 'card');
  behavior.id = 'ba-behavior';
  behavior.innerHTML = `
    <div class="section-heading"><h2>人机行为</h2><span class="pill">重启游戏服后生效</span></div>
    <div class="ba-behavior-grid"><div id="ba-combat"><h3>战斗</h3></div><div id="ba-social"><h3>聊天与显示</h3></div></div>`;
  const equipment = el('section');
  equipment.id = 'ba-equipment';
  equipment.innerHTML = '<div class="section-heading"><h2>武器与载具</h2><span class="pill">重启游戏服后生效</span></div>';
  damage.id = 'ba-damage';
  const anchors = [[quantity,'人数与分队'],[behavior,'人机行为'],[damage,'伤害倍率'],[equipment,'武器与载具']];
  for (const [target,label] of anchors) {
    const jump = button(label, () => {
      target.focus({preventScroll:true});
      target.scrollIntoView({block:'start'});
    });
    target.tabIndex = -1;
    jump.setAttribute('aria-controls', target.id);
    nav.append(jump);
  }
  function highlight() {
    if (page !== 'loadout') return;
    let active = 0;
    anchors.forEach(([target],i) => {
      if (target.getBoundingClientRect().top <= nav.offsetHeight + 28) active = i;
    });
    if (window.scrollY + innerHeight >= document.documentElement.scrollHeight - 2) active = anchors.length - 1;
    [...nav.children].forEach((b,i) => b.setAttribute('aria-current', i === active ? 'location' : 'false'));
  }
  window.addEventListener('scroll', highlight, {passive:true});
  window.addEventListener('resize', highlight);
  new MutationObserver(highlight).observe(bots, {attributes:true, attributeFilter:['class']});

  // The 0.8.6 renderer still updates these nodes. Only one visible count and
  // one visible vehicle toggle are editable, even after a config refresh.
  const retained = el('div', undefined, 'hidden');
  retained.append(grid, oldBar, $('damage-apply'), $('damage-reload'), $('loadout-reload'), $('save-fill'));
  bots.prepend(quantity, retained);
  $('ba-fill').append(fill);
  quantity.append($('bot-result'));
  $('ba-live-count').before($('fill-status'));
  $('fill-team1').previousElementSibling.textContent = '队伍 1 人机';
  $('fill-team2').previousElementSibling.textContent = '队伍 2 人机';
  $('fill-auto-fields').querySelector('label').textContent = '目标总人数';
  $('fill-enabled').closest('.fill-toolbar').classList.add('hidden');
  fill.querySelector('h3').textContent = '实时补位';
  fill.querySelector('.row-end').remove();
  weapons.querySelector('h3').textContent = '禁用武器与装备';
  weapons.querySelector('.header-actions').prepend($('loadout-total'));
  weapons.querySelector('p').textContent = '勾选的装备仅对人机禁用。每个兵种至少保留一种主武器，练枪时可选择「空手人机」。';
  vehicles.querySelector('h3').remove();
  equipment.append(vehicles, weapons, bots.querySelector('.performance-note'));
  bots.replaceChildren(nav, quantity, behavior, damage, equipment, retained);

  // Live switching and permanent rotation share one page, with a local save bar.
  const rotation = $('settings-rotation');
  rotation.querySelector('h3').textContent = '永久轮换';
  const edit = button('编辑轮换', () => {
    rotation.scrollIntoView({block:'start'});
    $('add-map').focus({preventScroll:true});
  }, 'edit-rotation');
  maps.querySelector('.header-actions').append(edit);
  rotation.querySelector('.section-heading').after(el('p','按下列顺序开局。修改地图、模式和回合数后保存，下次开服生效。','muted'));
  rotation.querySelector('.section-heading').append(button('返回当前轮换', () =>
    maps.scrollIntoView({block:'start'})));
  maps.append(rotation);

  function bar(host, key, caption) {
    const strip = el('div', undefined, 'save-bar ba-save');
    const status = el('span');
    status.id = key + '-status';
    status.setAttribute('role','status');
    const actions = el('div');
    const save = button(caption, () => saveSection(key,false), key + '-save');
    save.className = 'button primary';
    const apply = button('保存并重启游戏服', () => saveSection(key,true), key + '-restart');
    const reload = button('重新读取', () => reloadSection(key), key + '-reload');
    actions.append(reload,save,apply);
    strip.append(status,actions);
    host.append(strip);
    return {status,save,apply,reload};
  }
  const bars = {bots:bar(bots,'bots','保存人机设置'), maps:bar(maps,'maps','保存轮换')};
  const init = () => $('field-initialBots');
  const isBot = f => f.id === 'initialBots' || f.source === 'bot';
  let savedRotation = [];
  const pendingRestart = new Set();
  const baseLoad = loadConfig;
  loadConfig = async () => {
    await baseLoad();
    savedRotation = structuredClone(config.rotation);
    for (const id of ['ba-count-field','ba-combat','ba-social']) {
      $(id).querySelectorAll('label').forEach(n => n.remove());
    }
    for (const field of config.fields.filter(f => !f.hidden && isBot(f))) {
      const label = $('field-' + field.id).closest('label');
      if (field.id === 'botVehicles') { label.remove(); continue; }
      if (field.id === 'initialBots') {
        label.querySelector('span').textContent = '开服人机数';
        $('ba-count-field').append(label);
      } else {
        label.querySelector('span').textContent = field.label.replace(/^Bot /, '');
        if (field.id === 'botRandomRank') label.querySelector('small').textContent = '只改变局内显示，保留实际等级和战绩。';
        const social = ['botChat','botRoundChat','botRandomRank'].includes(field.id);
        $(social ? 'ba-social' : 'ba-combat').append(label);
      }
    }
    for (const card of $('config-fields').children) {
      if (!card.querySelector('[data-field]')) card.classList.add('hidden');
    }
    for (const link of [...$('settings-index').children]) {
      if (link.hash === '#settings-rotation' || $(link.hash.slice(1))?.classList.contains('hidden')) link.remove();
    }
    sync();
  };

  const selectedMode = () => !$('fill-enabled').checked ? 'fixed' : $('fill-mode').value;
  const humans = () => (state?.players || []).filter(p => p.guid && String(p.type) === '0').length;
  const capacity = () => live() ? state.maxPlayers : config.values.maxPlayers;
  const number = id => $(id).valueAsNumber;
  $('ba-modes').addEventListener('change', event => {
    const choice = event.target.value;
    $('fill-enabled').checked = choice !== 'fixed';
    if (choice !== 'fixed') $('fill-mode').value = choice;
    $('fill-enabled').dispatchEvent(new Event('input',{bubbles:true}));
  });
  $('ba-clear').onclick = () => {
    init().value = 0;
    init().dispatchEvent(new Event('input',{bubbles:true}));
    init().focus();
  };
  function fillDraft() {
    const current = state.botFill;
    if (!current) return null;
    const mode = selectedMode();
    return {
      enabled: mode !== 'fixed', mode: mode === 'fixed' ? current.mode : mode,
      target: mode === 'auto' ? number('fill-target') : current.target,
      reserve: mode === 'auto' ? number('fill-reserve') : current.reserve,
      team1: mode === 'teams' ? number('fill-team1') : current.team1,
      team2: mode === 'teams' ? number('fill-team2') : current.team2
    };
  }
  function modeView() {
    const mode = selectedMode(), fixed = mode === 'fixed';
    for (const radio of $('ba-modes').querySelectorAll('input')) {
      radio.checked = radio.value === mode;
      radio.disabled = locked() || (!state?.botFill && radio.value !== 'fixed');
    }
    $('ba-fill').hidden = fixed;
    put($('ba-count-hint'), fixed
      ? '范围 0～63，设为 0 可清空人机。下次开服或重启游戏服后生效。'
      : '游戏服先按此数量启动，再按上方设置调整。');
    const activeFill = live() && !fixed && state.botFill?.enabled && state.botFill.mode === mode;
    $('fill-status').hidden = !activeFill;
    $('fill-detail').hidden = !activeFill;
    $('fill-capacity').hidden = true;
    put($('fill-help'), mode === 'teams'
      ? '按队分配会暂停自动平衡。人机会为真人让位，空位恢复后自动补回。'
      : '真人加入时人机让位，离开后自动补回。请保持管理服务运行。');
    if (activeFill && !state.botFill.error) put($('fill-detail'),$('fill-detail').textContent.replaceAll('Bot','人机'));
    put($('ba-live-count'), live() && state.bots
      ? '当前人机 ' + state.bots.count + '  ·  真人 ' + humans() + '  ·  容量 ' + capacity()
      : state?.gameProcess === 'running' ? '等待游戏服连接' : '未开服 · 可预先保存');
    const plan = $('ba-plan');
    let hint = '', invalid = false;
    if (!fixed) {
      const f = fillDraft();
      if (mode === 'auto') {
        invalid = f.reserve >= f.target;
        const count = Math.max(0,Math.min(f.target,capacity()) - f.reserve - humans());
        hint = invalid ? '预留空位须小于目标总人数。' : Number.isFinite(count) ? '预计补入 ' + count + ' 名人机，已扣除真人和预留空位。' : '';
      } else {
        invalid = f.team1 + f.team2 + humans() > capacity();
        const total = f.team1 + f.team2;
        hint = !Number.isFinite(total) ? '' : invalid ? '两队人机合计超出当前可用席位。'
          : '两队共 ' + total + ' 名人机 · 尚余 ' + (capacity() - humans() - total) + ' 个席位';
      }
    } else if (live() && state.bots) {
      invalid = init().valueAsNumber > state.bots.maxDeploy;
      hint = '当前最多可部署 ' + state.bots.maxDeploy + ' 名人机。';
    }
    put(plan,hint);
    plan.classList.toggle('fill-invalid',invalid);
  }

  // ConfigStore persists one revision. Build each request from the last saved
  // snapshot, overlaying only fields owned by the page the user is saving.
  function changes(key) {
    const delta = {};
    for (const f of config.fields) {
      if (f.hidden || (key === 'bots') !== isBot(f)) continue;
      const control = f.id === 'botVehicles' ? $('loadout-vehicles') : $('field-' + f.id);
      if (f.id === 'botVehicles' && !loadoutUI.draft()) continue;
      const value = f.type === 'boolean' ? control.checked :
        f.type === 'number' || f.type === 'select' ? Number(control.value) : control.value;
      if (value !== config.values[f.id] || (f.type === 'number' && control.value === '')) delta[f.id] = value;
    }
    return delta;
  }
  const changed = key => key === 'maps' ? JSON.stringify(savedRotation) !== JSON.stringify(config.rotation)
    : Object.keys(changes(key)).length > 0 || (key === 'bots' && loadoutUI.dirty());
  const liveDraft = () => fillDirty || damageUI.dirty();
  const edited = key => changed(key) || (key === 'bots' && liveDraft());
  const keys = ['bots','maps','settings'];
  function saveHint(key,hasDraft,restart) {
    if (!live()) return hasDraft ? '未保存 · 下次开服生效' : '已保存 · 下次开服生效';
    if (hasDraft) return restart ? '未保存 · 需要重启游戏服' : '未保存 · 可实时应用';
    if (restart) return '已保存 · 等待重启';
    return key === 'bots' ? '补位和伤害可实时调整' : '重启游戏服后应用轮换';
  }
  function sync() {
    if (!config || !init()) return;
    modeView();
    const drafts = {settings:changed('settings'),maps:changed('maps'),bots:changed('bots')};
    dirty = Object.values(drafts).some(Boolean) || liveDraft();
    put($('dirty-indicator'),drafts.settings ? '有未保存修改' :
      pendingRestart.has('settings') ? '已保存，等待重启' : '已读取服务器设置');
    for (const [key, controls] of Object.entries(bars)) {
      const hasDraft = drafts[key] || (key === 'bots' && liveDraft());
      const needsRestart = drafts[key] || pendingRestart.has(key) ||
        (key === 'bots' && (state?.botDamage?.restartRequired || (fillDirty && selectedMode() === 'fixed')));
      put(controls.status,saveHint(key,hasDraft,needsRestart));
      controls.save.disabled = locked() || !hasDraft;
      controls.reload.disabled = locked();
      controls.apply.hidden = !live();
      controls.apply.disabled = locked();
      put(controls.apply,hasDraft ? '保存并重启游戏服' : '重启游戏服');
    }
    $('ba-clear').disabled = locked();
    highlight();
  }
  for (const element of [bots,maps,server]) {
    for (const event of ['input','change','click']) element.addEventListener(event, () => queueMicrotask(sync));
  }
  const renderPanel = renderState;
  renderState = () => {
    for (const job of state?.jobs || []) {
      if (job.status !== 'success' || seenJobs.has(job.id)) continue;
      if (['Start','Restart'].includes(job.action)) pendingRestart.clear();
      if (['RestartGame','Bots'].includes(job.action)) {
        pendingRestart.delete('bots');
        pendingRestart.delete('maps');
      }
    }
    renderPanel();
    sync();
  };
  for (const editor of [loadoutUI,damageUI]) {
    const show = editor.show;
    editor.show = async () => { await show(); sync(); };
  }

  function valid(key,restart) {
    const section = key === 'maps' ? rotation : key === 'bots' ? bots : $('settings-form');
    for (const field of section.querySelectorAll('input,select')) {
      if (field.getClientRects().length && !field.reportValidity()) return false;
    }
    if (key !== 'bots') return true;
    const mode = selectedMode(), f = fillDraft();
    if (mode === 'auto' && f.reserve >= f.target) throw Error('预留空位须小于目标总人数。');
    if (mode === 'teams' && f.team1 + f.team2 > capacity() - humans()) throw Error('请为当前真人保留席位。');
    if (mode === 'fixed' && restart && live() && number('field-initialBots') > state.bots?.maxDeploy)
      throw Error('当前最多可部署 ' + state.bots.maxDeploy + ' 名人机。');
    return true;
  }

  // Serialize reads/writes with the existing panel busy state. Keep other pages'
  // drafts in place across a save, including a partially edited map row.
  async function saveConfigPart(key) {
    const body = {revision:config.revision,values:{...config.values},
      rotation:key === 'maps' ? config.rotation : savedRotation};
    if (key !== 'maps') Object.assign(body.values,changes(key));
    if (key === 'bots' && loadoutUI.dirty()) body.loadout = loadoutUI.draft();
    const result = await api('config',body);
    const next = await api('config');
    if (key === 'maps') {
      savedRotation = structuredClone(next.rotation);
      materialUI.setRotation(savedRotation);
    }
    config.revision = next.revision;
    config.values = next.values;
    if (key === 'bots') loadoutUI.accept();
    if (result.changed && live()) pendingRestart.add(key);
    if (key === 'settings') {
      $('field-serverName').value = next.values.serverName;
      $('config-notice').textContent = result.changed ? '已保存。备份位置 ' + result.backup : '配置没有变化。';
      $('config-notice').className = 'notice good';
    }
  }
  async function saveSection(key,restart) {
    if (locked()) return;
    try {
      if (!valid(key,restart)) return;
      const fixed = key === 'bots' && selectedMode() === 'fixed';
      const deploy = fixed && restart && live();
      const title = key === 'settings' ? '重启全部服务' : '重启游戏服';
      const detail = (deploy ? '固定人机数将设为 ' + init().value + '。' : '') +
        '将保存本页的修改，当前玩家需要重新加入。其他页面的草稿不会保存。';
      if (restart && !await confirmAction(title,detail)) return;
      if (locked() || !valid(key,restart)) return;
      await action(async () => {
        const done = [];
        const host = key === 'bots' ? bots : key === 'maps' ? maps : server;
        host.inert = true;
        try {
          if (changed(key)) {
            await saveConfigPart(key);
            done.push(key === 'bots' ? '人机规则' : key === 'maps' ? '轮换' : '服务器设置');
          }
          if (key === 'bots' && fillDirty) {
            const wasEnabled = state.botFill.enabled;
            state.botFill = await api('bot-fill', fillDraft());
            fillDirty = false;
            if (wasEnabled && fixed && live()) pendingRestart.add('bots');
            done.push('人数模式');
          }
          if (key === 'bots' && damageUI.dirty()) {
            const response = await api('bot-damage',{percent:number('damage-percent'),revision:damageUI.draft()?.revision});
            state.botDamage = response;
            damageUI.accept(response);
            done.push('伤害');
          }
          if (restart) {
            if (deploy) await api('bots',{count:number('field-initialBots')});
            else await api('control',{action:key === 'settings' ? 'Restart' : 'RestartGame'});
            toast('已提交重启，完成后请核对运行状态。');
          } else toast(done.length ? '已保存' + done.join('、') + (pendingRestart.has(key) ? '，重启后全部生效。' : '。') : '配置没有变化。');
        } catch (error) {
          throw Error((done.length ? '已保存' + done.join('、') + '。' : '') + error.message);
        } finally {
          host.inert = false;
          sync();
        }
      });
    } catch (error) { report(error); }
  }
  saveConfig = restart => saveSection('settings',restart);

  async function reloadSection(key) {
    if (locked()) return;
    if (edited(key) && !await confirmAction('重新读取配置','放弃本页未保存的修改并从文件重新读取？')) return;
    let rebuildRows = false;
    await action(async () => {
      // A settings reload must not rebuild another page's pending edits.
      const other = keys.some(k => k !== key && edited(k));
      const external = other && (await api('config')).revision !== config.revision;
      if (external && !await confirmAction('配置已被其他程序修改',
          '无法安全合并文件。继续会重新读取全部配置，并放弃人机、轮换和服务器设置的所有草稿。')) return;
      if (!other || external) {
        await loadConfig();
        rebuildRows = true;
      } else if (key === 'maps') {
        config.rotation = structuredClone(savedRotation);
        rebuildRows = true;
      } else {
        for (const field of config.fields.filter(f => !f.hidden && isBot(f) === (key === 'bots'))) {
          if (field.id === 'botVehicles') continue;
          const input = $('field-' + field.id);
          input[field.type === 'boolean' ? 'checked' : 'value'] = config.values[field.id];
        }
      }
      if (key === 'bots' || external || !other) {
        fillDirty = false;
        await loadoutUI.reload();
        await damageUI.reload();
      }
      sync();
      toast('已重新读取配置。');
    });
    // The panel disables row actions created while a task is running.
    if (rebuildRows) renderRotation();
  }
  $('reload-config').addEventListener('click',event => {
    event.stopImmediatePropagation();
    reloadSection('settings');
  },true);
}
