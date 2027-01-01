// Only used by --smoke on the offline, dedicated BF4 BA Test installation.
// Exercise the actual form listeners and panel APIs. Never request a restart.
window.editorTest = 'running';
(async () => {
  const byId = id => document.getElementById(id);
  const ensure = (ok, name) => { if (!ok) throw Error(name); };
  const delay = ms => new Promise(resolve => setTimeout(resolve,ms));
  const input = (element,value) => {
    element.value = value;
    element.dispatchEvent(new Event('input',{bubbles:true}));
  };
  async function save(id) {
    await delay(50);
    ensure(!byId(id).disabled, id + ' disabled');
    byId(id).click();
    for (let n=0;n<100;n++) {
      await delay(50);
      if (!document.querySelector('main [inert]') && !byId('bots-reload').disabled) return;
    }
    throw Error(id + ' timed out');
  }
  const read = async name => (await fetch('/api/'+name)).json();
  const [base,kit,damage,initial,session] = await Promise.all(
    ['config','loadout','bot-damage','state','bootstrap'].map(read));
  ensure(base.values.serverName === 'BF4 BA Test' && base.values.advertiseAddress === '127.0.0.1' &&
    initial.botFill && !initial.online && !initial.busy && initial.gameProcess !== 'running','test isolation');
  const restore = async (key,body) => {
    const response = await fetch('/api/'+key,{method:'POST',
      headers:{'Content-Type':'application/json','X-Panel-Token':session.csrf},body:JSON.stringify(body)});
    ensure(response.ok,'restore ' + key);
  };
  const nextBots = base.values.initialBots === 4 ? 6 : 4;
  const nextDamage = damage.percent === 70 ? 80 : 70;
  const rounds = base.rotation[0].rounds === 1 ? 2 : 1;
  try {
    // Create drafts on three pages. Only the active save scope may change.
    byId('field-friendlyFire').click();
    input(document.querySelector('#rotation-editor input'),rounds);
    input(byId('field-initialBots'),nextBots);
    byId('bots-reload').click();
    ensure(byId('confirm-dialog').open, 'discard confirmation');
    byId('dialog-confirm').click();
    for (let i=0; i<60 && (byId('bots-reload').disabled || !byId('bots-save').disabled); i++) await delay(50);
    ensure(byId('field-initialBots').valueAsNumber === base.values.initialBots &&
      byId('field-friendlyFire').checked !== base.values.friendlyFire &&
      document.querySelector('#rotation-editor input').valueAsNumber === rounds, 'page-specific reload');
    byId('field-botRevive').click();
    input(byId('field-initialBots'),nextBots);
    document.querySelector('#ba-modes [value=auto]').click();
    input(byId('fill-target'),2);
    input(byId('fill-reserve'),2);
    await save('bots-save');
    ensure((await read('config')).revision === base.revision && !byId('bots-save').disabled, 'invalid reserve blocked before write');
    input(byId('fill-target'),33);
    input(byId('damage-percent'),nextDamage);
    document.querySelector('#loadout-presets [data-preset=unarmed]').click();
    await save('bots-save');
    const [after,weapons,hits,status] = await Promise.all(['config','loadout','bot-damage','state'].map(read));
    ensure(after.values.initialBots === nextBots && after.values.botRevive !== base.values.botRevive,'bot configuration');
    ensure(weapons.policy.unarmed && !after.values.botVehicles && !weapons.botVehicles,'unarmed + vehicles');
    ensure(hits.percent === nextDamage,'damage save');
    ensure(status.botFill.mode === 'auto' && status.botFill.enabled && status.botFill.target === 33 && status.botFill.reserve === 2,'fill save');
    ensure(after.rotation[0].rounds === base.rotation[0].rounds && after.values.friendlyFire === base.values.friendlyFire,'no leaked drafts');
    ensure(byId('bots-save').disabled && !byId('maps-save').disabled,'draft indicators');
    await save('maps-save');
    const maps = await read('config');
    ensure(maps.rotation[0].rounds === rounds && maps.values.initialBots === nextBots &&
      maps.values.friendlyFire === base.values.friendlyFire,'map scope');
    await save('save-config');
    const server = await read('config');
    ensure(server.values.friendlyFire !== base.values.friendlyFire && server.rotation[0].rounds === rounds &&
      server.values.initialBots === nextBots,'server scope');
    document.querySelector('#ba-modes [value=teams]').click();
    input(byId('fill-team1'),1);
    input(byId('fill-team2'),5);
    await save('bots-save');
    const teams = (await read('state')).botFill;
    ensure(teams.mode === 'teams' && teams.team1 === 1 && teams.team2 === 5,'team save');
    document.querySelector('#ba-modes [value=fixed]').click();
    byId('ba-clear').click();
    await save('bots-save');
    ensure(!(await read('state')).botFill.enabled && (await read('config')).values.initialBots === 0,'clear and disable fill');
  } finally {
    const current = await read('config');
    await restore('config',{revision:current.revision,values:base.values,rotation:base.rotation,loadout:kit.policy});
    await restore('bot-fill',initial.botFill);
    await restore('bot-damage',{revision:(await read('bot-damage')).revision,percent:damage.percent});
  }
})().then(() => {window.editorTest='passed';}, error => {
  window.editorTest = error.message + ' / ' + document.getElementById('toast').textContent;
});
