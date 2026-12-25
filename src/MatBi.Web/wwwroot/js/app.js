/* A page that shows a run in progress loads itself again (data-refresh, in seconds). MatBi as an app: the service worker (sw.js) and the button "Install the app" (data-install), which shows only where the browser offers it. */
(function () {
  'use strict';
  if ('serviceWorker' in navigator && window.isSecureContext) {
    window.addEventListener('load', function () { navigator.serviceWorker.register('/sw.js').catch(function () { /* the app works without it */ }); });
  }

  var refresh = document.querySelector('[data-refresh]');
  if (refresh && Number(refresh.dataset.refresh) > 0) {
    window.setTimeout(function () { window.location.replace(window.location.href); }, Number(refresh.dataset.refresh) * 1000);
  }

  // waiting for somebody to approve in another app: asked quietly, so that the page and the focus stay where they are
  var approval = document.querySelector('form[data-approval]');
  if (approval) {
    var look = function () {
      if (document.hidden) { window.setTimeout(look, 1000); return; }
      fetch(approval.action + '&quiet=true', { method: 'POST', body: new FormData(approval), credentials: 'same-origin' }).then(function (answer) { return answer.ok ? answer.json() : {}; }).catch(function () { return {}; }).then(function (answer) {
        if (answer.next) { window.location.assign(answer.next); } else { window.setTimeout(look, Number(approval.dataset.approval) * 1000); }
      });
    };
    window.setTimeout(look, Number(approval.dataset.approval) * 1000);
  }

  // the Enter key in a wish for the AI presses the button beside it, not the one that saves the form
  document.querySelectorAll('.bi-ask input').forEach(function (field) {
    field.addEventListener('keydown', function (e) { if (e.key === 'Enter' && !e.isComposing) { e.preventDefault(); field.closest('.bi-ask').querySelector('button').click(); } });
  });

  // the page of a link says in one sentence what it will show, for what is chosen right now
  var shows = document.querySelector('form[data-shows]');
  if (shows) {
    shows.addEventListener('change', function (e) {
      if (!e.target.name || e.target.name.indexOf('Open[') !== 0) { return; }
      var open = Array.from(new FormData(shows)).filter(function (x) { return x[0].indexOf('Open[') === 0 && x[1] !== ''; });
      fetch(shows.dataset.shows + '&' + new URLSearchParams(open), { credentials: 'same-origin' }).then(function (answer) { return answer.ok ? answer.text() : null; }).then(function (text) {
        if (text) { shows.querySelector('[data-shows-text]').textContent = text; }
      }).catch(function () { /* the sentence comes again after saving */ });
    });
  }

  // the page "Explore" shows the result as soon as something is chosen; a list with several choices waits until it is closed
  var explore = document.querySelector('form[data-explore]');
  if (explore) {
    var timer = 0;
    var before = new URLSearchParams(new FormData(explore)).toString();
    var go = function () {
      window.clearTimeout(timer);
      var fields = Array.from(new FormData(explore)).filter(function (x) { return typeof x[1] === 'string'; });
      if (new URLSearchParams(fields).toString() === before) { return; }
      var lines = {};
      ['f', 'fk', 'fv'].forEach(function (name) { lines[name] = fields.filter(function (x) { return x[0] === name; }).map(function (x) { return x[1]; }); });
      var address = fields.filter(function (x) { return x[1] !== '' && !lines[x[0]] && !(x[0] === 'c' && x[1] === 'None'); });
      lines.f.forEach(function (column, i) { if (column) { address.push(['f', column], ['fk', lines.fk[i]], ['fv', lines.fv[i]]); } });
      window.location.assign(explore.action + '?' + new URLSearchParams(address));
    };
    explore.addEventListener('submit', function (e) { e.preventDefault(); before = ''; go(); });
    explore.addEventListener('change', function (e) {
      // a filter without a value says nothing yet
      var line = e.target.closest('.bi-filters .bi-fields');
      if (line && line.querySelector('[name=f]').value && !line.querySelector('[name=fv]').value && !/^(Empty|Filled)$/.test(line.querySelector('[name=fk]').value)) { return; }
      window.clearTimeout(timer);
      var wait = function () { if (document.querySelector('.mat-picker__trigger[aria-expanded=true]')) { timer = window.setTimeout(wait, 250); } else { go(); } };
      timer = window.setTimeout(wait, e.target.name === 'pk' && e.target.value === 'Between' ? 60000 : 150);
    });
  }

  var offer = null;
  var buttons = document.querySelectorAll('[data-install]');
  function show(on) { buttons.forEach(function (button) { button.hidden = !on; }); }
  window.addEventListener('beforeinstallprompt', function (e) { e.preventDefault(); offer = e; show(true); });
  window.addEventListener('appinstalled', function () { offer = null; show(false); });
  buttons.forEach(function (button) {
    button.addEventListener('click', function () { if (offer) { offer.prompt(); offer = null; show(false); } });
  });
})();
