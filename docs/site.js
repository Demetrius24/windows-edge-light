(function () {
  'use strict';

  var REPO = 'Demetrius24/windows-edge-light';
  var API = 'https://api.github.com/repos/' + REPO + '/releases/latest';
  var RELEASES = 'https://github.com/' + REPO + '/releases';
  var RELEASES_LATEST = RELEASES + '/latest';

  var I18N = {
    uk: {
      title: 'Edge Light для Windows — світна рамка екрана під час відеодзвінків',
      cta: 'Завантажити для Windows',
      ctaVersion: 'Завантажити Edge Light {v}',
      meta: 'Версія {v} · {date} · {size} МБ · Windows 10/11',
      metaNoAsset: 'Версія {v} · {date} · відкрити реліз на GitHub',
      err: 'Не вдалося отримати останній реліз. Кнопка веде на сторінку релізів GitHub.',
      loading: 'Шукаю останню версію…',
      navFeatures: 'Можливості', navHow: 'Як це працює', navReq: 'Вимоги',
      allReleases: 'Усі релізи',
      eyebrow: 'EDGE LIGHT ДЛЯ WINDOWS',
      h1: 'Світна рамка по краях екрана, поки в роботі камера',
      lead: 'Під час відеодзвінка рамка мʼяко підсвічує обличчя з країв монітора. Вона не перекриває кліки й не потрапляє в демонстрацію екрана.',
      platformNote: 'Безкоштовно · Windows 10 2004+ і Windows 11 · Права адміністратора не потрібні',
      caption: 'Рамка 10 px, 4300 K, 65 %. Глядачі в демонстрації екрана бачать чистий екран.',
      featuresH: 'Чому Edge Light',
      featuresSub: 'Програма повторює Edge Light з macOS для Windows: працює сама, тихо живе в треї й не заважає дзвінку.',
      f1H: 'Автоматично під час дзвінка', f1P: 'Рамка вмикається, коли камера реально стрімить. Дзвінок із вимкненою камерою її не вмикає.',
      f2H: 'Своя ширина й температура', f2P: 'Ширина 10–90 px, температура 2000–6500 K, інтенсивність 0–100 %. Зміни видно одразу.',
      f3H: 'Кілька моніторів', f3P: 'Список екранів із роздільністю й вибір, на яких малювати. Різні DPI підтримуються.',
      f4H: 'Не видно в демонстрації', f4P: 'Глядачі бачать чистий екран, а власник — рамку на своєму моніторі. Windows 10 2004+.',
      f5H: 'Тихі оновлення', f5P: 'Програма сама перевіряє релізи на GitHub і замінює свій файл на новішу версію при виході.',
      f6H: 'Нічого не захоплює', f6P: 'Камера не відкривається, мікрофон не слухається, зображення нікуди не передається.',
      howH: 'Як почати',
      howSub: 'Три кроки. Кнопка вище завжди веде на останню версію з GitHub Releases — новий реліз зʼявляється на сторінці сам.',
      s1H: 'Завантажте інсталятор', s1P: 'Натисніть кнопку завантаження. Сторінка сама візьме найновіший файл setup.exe з GitHub.',
      s2H: 'Запустіть і натисніть «Далі»', s2P: 'Права адміністратора не потрібні. Програма ставиться в теку користувача й додає ярлик у «Пуск».',
      s3H: 'Увімкніть камеру в дзвінку', s3P: 'Рамка зʼявиться сама. Програма живе в треї й вмикається при вході в систему.',
      updateH: 'Оновлення без ручної роботи.',
      updateP: 'Кожна нова версія виходить як GitHub Release з файлом setup.exe. Ця сторінка читає GitHub API при кожному відкритті, тому кнопка завжди вказує на останній реліз. Уже встановлена програма теж оновлюється сама.',
      reqH: 'Вимоги й безпека', req1H: 'Система', req2H: 'Дані',
      req1a: 'Windows 10 2004+ або Windows 11',
      req1b: 'Окремий .NET не потрібен: exe зібраний self-contained',
      req1c: 'Права адміністратора не потрібні',
      req1d: 'Для автоматичного режиму потрібна камера',
      req2a: 'Камера й мікрофон не відкриваються',
      req2b: 'Налаштування зберігаються лише на компʼютері',
      req2c: 'Мова інтерфейсу: українська та англійська',
      req2d: 'Код відкритий, ліцензія MIT'
    },
    en: {
      title: 'Edge Light for Windows — a glow frame around the screen during video calls',
      cta: 'Download for Windows',
      ctaVersion: 'Download Edge Light {v}',
      meta: 'Version {v} · {date} · {size} MB · Windows 10/11',
      metaNoAsset: 'Version {v} · {date} · open the release on GitHub',
      err: 'Could not load the latest release. The button opens the GitHub releases page.',
      loading: 'Looking for the latest version…',
      navFeatures: 'Features', navHow: 'How it works', navReq: 'Requirements',
      allReleases: 'All releases',
      eyebrow: 'EDGE LIGHT FOR WINDOWS',
      h1: 'A glow frame around the edges of the screen while the camera is in use',
      lead: 'During a video call the frame softly lights your face from the edges of the monitor. It does not block clicks and does not show up in screen sharing.',
      platformNote: 'Free · Windows 10 2004+ and Windows 11 · No administrator rights needed',
      caption: 'Frame 10 px, 4300 K, 65 %. Viewers of a screen share see a clean screen.',
      featuresH: 'Why Edge Light',
      featuresSub: 'The program brings Edge Light from macOS to Windows: it works on its own, lives quietly in the tray and does not get in the way of a call.',
      f1H: 'Automatic during a call', f1P: 'The frame turns on when the camera is really streaming. A call with the camera off does not turn it on.',
      f2H: 'Your width and temperature', f2P: 'Width 10–90 px, temperature 2000–6500 K, intensity 0–100 %. Every change is visible at once.',
      f3H: 'Multiple monitors', f3P: 'A list of screens with their resolution and a choice of which ones to draw on. Different DPI is supported.',
      f4H: 'Hidden from screen sharing', f4P: 'Viewers see a clean screen, while the owner sees the frame on their own monitor. Windows 10 2004+.',
      f5H: 'Silent updates', f5P: 'The program checks GitHub releases by itself and swaps its file for a newer version on exit.',
      f6H: 'Captures nothing', f6P: 'The camera is not opened, the microphone is not listened to, and no image is sent anywhere.',
      howH: 'Get started',
      howSub: 'Three steps. The button above always points to the latest GitHub Release — a new release appears on the page by itself.',
      s1H: 'Download the installer', s1P: 'Press the download button. The page picks the newest setup.exe file from GitHub.',
      s2H: 'Run it and click “Next”', s2P: 'No administrator rights are needed. The program installs into your user folder and adds a Start menu shortcut.',
      s3H: 'Turn on the camera in a call', s3P: 'The frame turns on by itself. The program lives in the tray and starts at sign-in.',
      updateH: 'Updates without manual work.',
      updateP: 'Each new version ships as a GitHub Release with a setup.exe file. This page reads the GitHub API on every visit, so the button always points to the latest release. The installed program updates itself too.',
      reqH: 'Requirements and privacy', req1H: 'System', req2H: 'Data',
      req1a: 'Windows 10 2004+ or Windows 11',
      req1b: 'No separate .NET needed: the exe is self-contained',
      req1c: 'No administrator rights needed',
      req1d: 'A camera is needed for automatic mode',
      req2a: 'The camera and microphone are not opened',
      req2b: 'Settings are stored on your computer only',
      req2c: 'Interface languages: Ukrainian and English',
      req2d: 'Open source, MIT license'
    }
  };

  var lang = 'uk';
  try {
    var saved = localStorage.getItem('edge-light-lang');
    if (saved === 'uk' || saved === 'en') lang = saved;
  } catch (e) { /* storage may be blocked */ }

  var cta = document.getElementById('download');
  var ctaLabel = document.getElementById('cta-label');
  var meta = document.getElementById('release-meta');
  var release = null;

  function applyLang() {
    document.documentElement.lang = lang;
    document.title = I18N[lang].title;
    document.querySelectorAll('[data-i18n]').forEach(function (el) {
      var key = el.getAttribute('data-i18n');
      if (I18N[lang][key] !== undefined) el.textContent = I18N[lang][key];
    });
    document.querySelectorAll('.lang button').forEach(function (b) {
      b.setAttribute('aria-pressed', String(b.getAttribute('data-lang') === lang));
    });
    render();
  }

  function render() {
    var t = I18N[lang];
    if (release) {
      var v = String(release.tag_name || release.name || '').replace(/^v/i, '');
      ctaLabel.textContent = (v ? t.ctaVersion.replace('{v}', v) : t.cta);
      var asset = pickAsset(release.assets || []);
      if (asset) {
        cta.href = asset.browser_download_url;
        meta.innerHTML = '';
        var span = document.createElement('span');
        span.className = 'pill';
        span.textContent = 'v' + v;
        meta.appendChild(span);
        meta.appendChild(document.createTextNode(' ' + formatMeta(t.meta, {
          v: v,
          date: formatDate(release.published_at || release.created_at),
          size: (asset.size / 1048576).toFixed(1)
        })));
      } else {
        cta.href = RELEASES_LATEST;
        meta.textContent = formatMeta(t.metaNoAsset, { v: v, date: formatDate(release.published_at || release.created_at) });
      }
    } else if (meta.dataset.state === 'error') {
      ctaLabel.textContent = t.cta;
      cta.href = RELEASES;
      meta.innerHTML = '';
      var err = document.createElement('span');
      err.className = 'err';
      err.textContent = t.err;
      meta.appendChild(err);
    } else {
      ctaLabel.textContent = t.cta;
      meta.textContent = t.loading;
    }
  }

  function pickAsset(assets) {
    return assets.filter(function (a) { return /setup\.exe$/i.test(a.name); })[0]
      || assets.filter(function (a) { return /\.exe$/i.test(a.name); })[0]
      || null;
  }

  function formatMeta(tpl, vals) {
    return tpl.replace('{v}', vals.v).replace('{date}', vals.date).replace('{size}', vals.size);
  }

  function formatDate(iso) {
    try {
      return new Intl.DateTimeFormat(lang === 'en' ? 'en-GB' : 'uk-UA', {
        day: 'numeric', month: 'long', year: 'numeric'
      }).format(new Date(iso));
    } catch (e) {
      return String(iso || '').slice(0, 10);
    }
  }

  document.querySelectorAll('.lang button').forEach(function (b) {
    b.addEventListener('click', function () {
      lang = b.getAttribute('data-lang');
      try { localStorage.setItem('edge-light-lang', lang); } catch (e) { /* ignore */ }
      applyLang();
    });
  });

  applyLang();

  if (!window.fetch) {
    meta.dataset.state = 'error';
    render();
    return;
  }

  fetch(API, { cache: 'no-store', headers: { Accept: 'application/vnd.github+json' } })
    .then(function (r) {
      if (!r.ok) throw new Error('HTTP ' + r.status);
      return r.json();
    })
    .then(function (data) {
      if (!data || !data.tag_name) throw new Error('empty release');
      release = data;
      render();
    })
    .catch(function () {
      release = null;
      meta.dataset.state = 'error';
      render();
    });
})();
