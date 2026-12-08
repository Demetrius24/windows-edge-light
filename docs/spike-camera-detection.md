# Spike: детекція камери через ConsentStore

Фаза 0. Мета — довести або опровергнути, що `HKCU\...\ConsentStore\webcam` дає
надійні події старт/стоп для п'яти цілей: Zoom, новий Teams, класичний Teams,
Meet у Chrome, Meet в Edge. Камеру програма **не відкриває**.

## Як запускати

Потрібен .NET 8 SDK. Якщо в системі лише рантайм, SDK поставлено локально в
`C:\Users\<user>\.dotnet`:

```bash
export DOTNET_ROOT='C:\Users\<user>\.dotnet'
export PATH="/c/Users/<user>/.dotnet:$PATH"
```

З кореня репозиторію:

```bash
dotnet run --project src/EdgeLight.CameraSpike -- matrix      # що вже є в реєстрі
dotnet run --project src/EdgeLight.CameraSpike -- snapshot    # усі ключі
dotnet run --project src/EdgeLight.CameraSpike -- sim         # синтетичний таймлайн (не дзвінок)
dotnet run --project src/EdgeLight.CameraSpike -- watch       # реальне стеження
```

`watch` пише в `./logs/camera-<дата>.log` (людський) і `.jsonl` (машинний).

## Тести логіки без дзвінків

```bash
dotnet run --project tests/EdgeLight.CameraSpike.Tests
```

8 сценаріїв дебаунсу на синтетичних знімках і ручному годиннику:
короткий блип не вмикає, короткий стоп не вимикає, два застосунки в одній події,
`stop < start`, `start = 0`, порожній знімок.

## Протокол матриці

Для кожної цілі — окремий прогін `watch`, щоб у логу була чиста пара START/STOP:

| Ціль | Дія | Що фіксуємо |
| --- | --- | --- |
| Zoom | Start Video у зустрічі → Stop Video → Leave | латентність START/STOP, чи зникає рамка після виходу |
| Teams (new) | Join → Camera on → Camera off → Leave | ключ `MSTeams_8wekyb3d8bbwe` |
| Teams (classic) | те саме | `NonPackaged\...\Teams.exe` |
| Chrome / Meet | meet.google.com → Turn on camera → Stop | ключ `chrome.exe` |
| Edge / Meet | те саме в Edge | ключ `msedge.exe` |

Записувати в таблицю: `START` (латентність = час події мінус момент, коли камеру
ввімкнули руками), `STOP`, чи залишився ключ «залиплим» після краху застосунку,
і чи збігається з LED камери.

## Результат перевірки на реальній машині (06.12.2026)

Windows 11 Pro 26H2, build 26300. **ConsentStore не оновлює usage-мітки взагалі:**

- Google Meet у Opera (відео й звук працювали) — 0 записів і по `webcam`, і по `microphone`;
- застосунок «Камера» (packaged, `Microsoft.WindowsCamera_8wekyb3d8bbwe`) — теж 0, хоча зображення й LED були;
- ключі оновлюються лише при зміні дозволу (`LastSetTime`), не при використанні;
- `camsvc` і `FrameServer` у нормі, політик `AppPrivacy` немає, дозволи `Allow` — тобто це не конфігурація користувача.

Висновок: будувати автоматичний режим лише на реєстрі не можна. Додано друге джерело —
`AudioSessionUsageSource` (WASAPI, активні сесії запису на default-мікрофоні).

```bash
dotnet run --project src/EdgeLight.CameraSpike -- watch --source both   # default
dotnet run --project src/EdgeLight.CameraSpike -- watch --source camera
dotnet run --project src/EdgeLight.CameraSpike -- sessions              # діагностика сесій
```

`--source both` = реєстр АБО мікрофон. Перевірено: `sessions` бачить сесії Opera/Chrome/Freebuff,
тобто COM-шлях живий; активна сесія запису = «людина в дзвінку».

### Перший реальний лог (Meet у Opera, 06.12.2026)

```
04:42:59.103 RAW   камера зайнята: Opera (mic)
04:42:59.575 START Opera (mic) | debounce 300 ms
04:43:43.068 RAW   камера вільна
04:43:44.021 STOP  Opera (mic) | debounce 800 ms
```

### Результати матриці (станом на 06.12.2026, 05:00)

| Ціль | Джерело | Результат | Латентність |
| --- | --- | --- | --- |
| Meet у Opera | audio | 1 START / 1 STOP, дзвінок 44 с | 472 / 953 мс |
| Zoom | audio | 1 START / 1 STOP, дзвінок 54 с | 476 / 902 мс |
| Teams (new) | audio | 1 START / 1 STOP, дзвінок 27 с | 482 / 882 мс |
| Meet у Chrome / Edge | — | ще не перевірено (ключів у реєстрі немає) | — |

Три застосунки з трьох дали рівно одну пару подій без смикання, хоча в Zoom перемикали аудіопристрої — дебаунс 800 мс це покриває.
Назви в логу уніфіковані через `AppCatalog` (`Zoom (mic)`, `Teams (new, MSIX) (mic)`), `appId` — шлях до .exe, `key` — `audio:<pid>`.

- тривалість дзвінка за логом ≈ 44 с;
- латентність START ≈ 470 мс (poll 200 + debounce 300), STOP ≈ 950 мс — збігається з розрахунком;
- ChatGPT і Freebuff тримають сесії запису відкритими, але в стані `inactive` — фільтр за
  `AudioSessionState.Active` їх відсікає, тобто «відкритий пристрій» ≠ «людина говорить».

### Наслідок для архітектури (застаріло, див. нижче)

На 26H2 реєстр не годиться як основне джерело. Тимчасово тригером була аудіосесія; реєстр лишався
як додаткове джерело там, де він ще пише (старіші збірки).

## Оновлення: суто камера через MF Sensor Activity

Мікрофон як тригер прибрано: дзвінок із вимкненою камерою не має вмикати рамку.
Замість аудіосесій використовується офіційний Media Foundation API
`MFCreateSensorActivityMonitor` (`mfsensorgroup.dll`, Win10 1703+):

- `IMFSensorActivitiesReportCallback.OnActivitiesReport` віддає повний знімок активності камер;
- для кожного процесу `IMFSensorProcessActivity::GetStreamingState` = «камера реально віддає кадри»,
  саме це і вмикає рамку (не «пристрій відкритий», не мікрофон);
- імена застосунків — з PID через `Process.MainModule` + `AppCatalog`, як і раніше;
- `src/EdgeLight.Core/Camera/SensorActivityCameraUsageSource.cs` тримає монітор у фоні й віддає
  останній звіт через звичайний `Read()`, тому дебаунс і решта логіки не змінилися.

Реєстр `ConsentStore\webcam` лишається другим джерелом для старіших збірок, де він ще пише.

Перевірка API на цій машині:

```bash
dotnet run --project src/EdgeLight.CameraSpike -- snapshot --source mf
# mf monitor: запущено · перший звіт: так
```

Монітор запускається і система надсилає звіти; порожній список = камеру зараз ніхто не стрімить.
`--source audio` лишається лише діагностикою WASAPI-сесій.

## Що вже відомо з коду

- Ключ верхнього рівня — Packaged (package family name), `NonPackaged\<шлях із #>` — .exe.
- Активна = `LastUsedTimeStart != 0 && (LastUsedTimeStop == 0 || Stop < Start)`.
- Браузерні ключі не розрізняють вкладку: `chrome.exe` означає «Chrome узяв камеру».
- Контейнер `NonPackaged` пропускається як запис.
- Дебаунс: старт 300 мс, стоп 800 мс; латентність обмежена `poll + debounce`.
