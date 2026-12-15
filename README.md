# Edge Light для Windows

**Українська** · [English](README.en.md)

Світна рамка по краях екрана, поки в роботі камера — як Edge Light у macOS.
Під час відеодзвінка рамка м'яко підсвічує обличчя з країв монітора, не перекриває
кліки й не потрапляє в демонстрацію екрана.

![Прев'ю рамки на робочому столі](docs/design/preview-1_50(2).png)

## Можливості

- **Автоматично під час дзвінка.** Рамка вмикається, коли камера реально стрімить.
  Сигнал — суто камера: дзвінок із вимкненою камерою рамку не вмикає.
- **Ширина 10–90 px з кроком 10**, температура 2000–6500 K із кольоровою шкалою,
  інтенсивність 0–100 %.
- **Кілька моніторів.** Список екранів із роздільністю, вибір, на яких малювати;
  різні DPI та різні роздільності підтримуються.
- **«Вікно» навколо курсора**, щоб бачити, що під рамкою.
- **Не потрапляє в демонстрацію екрана.** Глядачі бачать чистий екран, а власник —
  рамку на своєму моніторі (Windows 10 2004+).
- **Трей.** Програма живе в системному треї: згортання ховає панель, а рамка
  й детекція камери працюють далі. Подвійний клік по іконці повертає панель.
- **Завжди в автозапуску.** При вході в систему програма стартує сама, згорнутою
  в трей. Окремого перемикача немає: без запуску вона не побачить дзвінок.
- **Запам'ятовує все саме.** Ширина, температура, інтенсивність, мова й вибір
  екранів пишуться у файл одразу після зміни. Кнопки «Зберегти» немає.
- **Один екземпляр.** Повторний запуск не додає другу іконку в треї — він просто
  показує панель тієї копії, що вже працює.
- **Тихі оновлення.** Програма сама перевіряє релізи на GitHub, у фоні
  завантажує новий `EdgeLight.exe` і підміняє файл при виході. Без діалогів
  і написів в інтерфейсі.
- **Українська та англійська** мови з перемикачем у панелі.
- **Нічого не захоплює.** Камера не відкривається, мікрофон не слухається,
  зображення нікуди не передається.

## Вимоги

- Windows 10 2004+ або Windows 11 (для приховування рамки з демонстрації екрана).
- [.NET 8 SDK](https://dotnet.microsoft.com/download) — для збірки з коду.
  Готовий `.exe` зібраний self-contained, окремий рантайм не потрібен.

## Встановлення

Готовий інсталятор ставить програму як звичайну Windows-програму: ярлик
у меню «Пуск», рядок у «Програми й засоби», деінсталятор `unins000.exe`.
Права адміністратора не потрібні — все ставиться в `%LOCALAPPDATA%\Programs\Edge Light`.
Це навмисно: тихе оновлення підміняє exe у теці програми, а в `Program Files`
без адміна це неможливо.

1. Завантажте `EdgeLight-x.y.z-setup.exe` з
   [релізів](https://github.com/Demetrius24/windows-edge-light/releases).
2. Запустіть його й натисніть «Далі».

Тихі оновлення працюють і для встановленої копії: програма сама замінює
свій exe на новішу версію, інсталятор для цього не потрібен.

Збірка інсталятора (потрібен [Inno Setup 6](https://jrsoftware.org/isdl.php)):

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File installer/build.ps1
```

Результат — `dist/EdgeLight-<версія>-setup.exe`. Версія береться з exe,
тобто з `src/EdgeLight.App/EdgeLight.App.csproj`.

## Збірка й запуск

```bash
dotnet build src/EdgeLight.App
dotnet run --project src/EdgeLight.App
```

Публікація одним self-contained файлом:

```bash
dotnet publish src/EdgeLight.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/EdgeLight
```

## Тести й діагностика

```bash
# 8 сценаріїв дебаунсу на синтетичних знімках і ручному годиннику
dotnet run --project tests/EdgeLight.CameraSpike.Tests

# CLI для перевірки детекції камери
dotnet run --project src/EdgeLight.CameraSpike -- watch --source mf
dotnet run --project src/EdgeLight.CameraSpike -- snapshot --source mf
dotnet run --project src/EdgeLight.CameraSpike -- matrix
```

Офскрін-перевірки без живого екрана:

```bash
dotnet run --project src/EdgeLight.App -- --render %TEMP%\edge-light
dotnet run --project src/EdgeLight.App -- --overlay-probe %TEMP%\edge-light-overlay.txt
```

`--render` малює PNG рамки та профілі яскравості, `--overlay-probe` перевіряє
прямокутники оверлеїв на кожному моніторі (DPI, роздільність, виключення з захоплення).

Журнал і налаштування лежать у `%LOCALAPPDATA%\EdgeLight`: `edge-light.log`
(старт, стан камери, оновлення, помилки) і `settings.json`.

## Як визначається дзвінок

- **Основне джерело — Media Foundation Sensor Activity** (`IMFSensorActivityMonitor`):
  система сама повідомляє, який процес тримає камеру і чи він реально віддає кадри
  (`GetStreamingState`). Камера при цьому не відкривається.
- **Додаткове джерело** — `HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam`
  для старіших збірок Windows, де реєстр ще пише usage-мітки.
- **Мікрофон не використовується.** WASAPI-сесії лишились тільки як діагностика
  (`--source audio`) у spike-CLI.

Деталі — у [docs/spike-camera-detection.md](docs/spike-camera-detection.md).

## Структура

| Шлях | Що робить |
| --- | --- |
| `src/EdgeLight.App` | WPF-панель, оверлей, рендер рамки |
| `src/EdgeLight.Core` | Детекція камери, контракти й спільна логіка |
| `src/EdgeLight.CameraSpike` | CLI для дослідження детекції (watch/snapshot/matrix) |
| `tests/EdgeLight.CameraSpike.Tests` | Сценарії дебаунсу |
| `docs/design` | Специфікація свічення, дизайн-система, прев'ю |

## Відомі обмеження

- Приховування рамки з демонстрації екрана працює лише на Windows 10 2004+;
  на старіших збірках рамка лишається видимою.
- Без камери на машині автоматичний режим ніколи не ввімкнеться.

## Ліцензія

[MIT](LICENSE) © 2026 Dmytro.

Шпалери в прев'ю (`src/EdgeLight.App/Assets/wallpaper.jpg`) — згенероване
зображення у стилі Windows 11, не оригінальні шпалери Microsoft.
