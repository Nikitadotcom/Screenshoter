# REA: анализ целевого приложения

Дата анализа: 2026-12-01. Инструмент: REA MCP (`inspect_managed_artifact`,
`inspect_managed_members`, `inspect_analysis_view`). Анализ **статический**:
сборка не загружалась в CLR, C# не декомпилировался, оригинальный код не
исполнялся.

## Идентичность артефакта

| Поле | Значение |
|---|---|
| Файл | `C:\Program Files\Skrinshoter\Skrinshoter.exe` |
| SHA-256 | `01b2fc3c3838528a9f87bc39771a17796d3ca15a72526cb0fb22075265085276` |
| Размер | 1 537 264 байт |
| Формат | PE32+ (x86_64), CLI, IL-only |
| Runtime | .NET Framework 4.8 (`v4.0.30319`) |
| Сборка | `Skrinshoter`, 1.0.0.0, MVID `a57a228d-57b0-456b-bacb-e556798e9202` |
| Метаданные | 733 TypeDef, 3 736 MethodDef, 52 AssemblyRef, 3 ManifestResource |
| Версия продукта | «Скриншотер» 4.84 (по установленному пакету) |

Зависимости рядом: WPF (`Hardcodet.NotifyIcon.Wpf`, `Emoji.Wpf`,
`Microsoft.Xaml.Behaviors`), NAudio (WASAPI), FFmpeg (`FFmpeg.AutoGen`,
`avcodec-60.dll`, `ScreenCaptureDda/Gdi/Wgc`), `CameraCapture.dll`,
`KeyboardHook.dll`, `MouseHook.dll`, `MediatR`, `Newtonsoft.Json`,
`NLog`, `DynamicExpresso`.

## Журнал Evidence

| Evidence ID | Что содержит |
|---|---|
| `ev_6883d4bb57c6717f2ddaf261bef979afe8cb6d5c804615ad16cd2573cc613d2c` | полный `inspect_managed_artifact` (PE/CLI/метаданные) |
| `ev_cfc0ff0168cdcacbef6efa8fa118b7f59f95bad306440793f563125e7202b691` | summary-срез артефакта |
| `ev_e140bced1401847f60815171e04a7e0e5bc9ae3f87f25537aa0bc6ce5766af3f` | полный `inspect_managed_members` (40 361 строка) |
| `ev_c32a0d86f530ea476773a800927dcb2c8c2e1ec2c45ee539f9df1018c2913997` | summary-срез членов |
| `ev_5ea957e20ba2bf54047db346b0140a6c3eaf56a1efd987d08e0450c947002ddd` | страница типов (733 полных имени) |
| `ev_971c25b1e1f30df3ac2f670c0fa0681d6fcdbb59757667ffa7531733c89a3f30` | страница user strings (1 022 литерала) |

Ограничения REA для этого файла: «Static inspection did not load the
assembly, resolve dependencies through a CLR, decompile C#, or execute target
code». Выводы о поведении ниже — это **наблюдаемые имена/строки/настройки**
плюс инженерная реконструкция, а не выполнение оригинала.

## Что показал анализ

### Пространства и подсистемы

`SkrinshoterApp` содержит, среди прочего:

- `App`, `Program`, `TrayIconService`, `NotifyIcon*`, `NotificationService`;
- `KeyboardHotkeyService`, `MouseHotkeyService`, `Hotkey`, `HotkeyJsonConverter`;
- `OverlayWindow`, `OverlayWindowManager`, `AreaSelectionManager`,
  `SelectionManager`, `SelectionHintObject`;
- `ScreenshotEditor`, `ScreenshotEditingWindowManager`,
  `ScreenshotEditingDrawingWindow`, `ScreenshotEditingActionWindow`,
  `ScreenshotEditingAiWindow`, `ScreenshotEditingWindow` и объекты рисования
  `ArrowObject`, `BlurObject`, `LineObject`, `MarkerObject`, `NumberObject`,
  `OvalObject`, `PensilObject`, `RectangleObject`, `TextObject`;
- `UndoManager`, `AddObjectAction`, `DeleteObjectAction`,
  `ChangeObjectStateAction`;
- `Settings`, `SettingsManager`, `SettingsNormalizer`, `SettingsStorage`,
  `SettingsWindow`, вкладки `GeneralTabView`, `ScreenshotsTabView`,
  `VideoTabView`, `HotkeysTabView`;
- запись: `VideoRecordingWindowManager`, `VideoRecordingControlWindow`,
  `VideoRecordingAreaSelection`, `VideoRecordingCameraWindow`,
  `VideoRecordingLowDiskSpaceWindow`, `scrrec` (дочерний процесс FFmpeg);
- аудио/камера: `AudioDevices.AudioDeviceEnumerator`,
  `SelectAudioDevicesVM`, `SelectCameraDevicesVM`, `CameraCapture.dll`;
- облако/лицензии: `SkrApiFileUpload`, `RealTimeFileUpload`,
  `LicenseManager`, `LicenseKeyWindow`, `AppUpdateChecker`, `StatsSender`.

### Пользовательские строки (UI-факты)

Из `#US` (1 022 строки) подтверждены подписи и сценарии:

- «Сделать скриншот», «Записать видео»;
- «Начать запись (Enter)», «Завершить запись», «Пауза», «Продолжить запись»,
  «Отменить запись», «Выбрать микрофон», «Выбрать источник системного звука»,
  «Выбрать камеру»;
- тултипы редактора: `ScreenshotEditing_ArrowToolTip`, `BlurToolTip`,
  `CopyToClipboardToolTip`, `DoOcrToolTip`, `AskAiToolTip`, `PrintToolTip`,
  `SaveToFileToolTip` и т. п.;
- команды `cmd_make_region_screenshot`, `cmd_make_video`;
- формат аргументов дочернего процесса:
  `--sharedMemoryName "{0}" --x {1} --y {2} --width {3} --height {4}`;
- URI XAML-окон (`.../screenshotediting/*.xaml`, `.../videorecording/*.xaml`),
  что подтверждает состав окон.

### Настройки (локальный конфиг, не артефакт)

Из `%LOCALAPPDATA%\Skrinshoter\settings.json` получен фактический набор
параметров и значений по умолчанию:

- горячие клавиши хранятся как VK-коды через запятую:
  - `hotkey_region_screenshot: "44"` → `PrintScreen`;
  - `hotkey_active_window_screenshot: "18,44"` → `Alt+PrintScreen`;
  - `hotkey_full_screenshot: "16,44"` → `Shift+PrintScreen`;
  - `hotkey_video_recoding_activation: "17,44"` → `Ctrl+PrintScreen`;
  - `hotkey_video_recoding_pause: "16,19"` → `Shift+Pause`;
- `screenshot_file_type: "Jpeg"`, `jpeg_quality: 80`;
- шаблоны имён `Скриншот-{YYYY}{MM}{DD}-{hh}{mm}{ss}`,
  `Видео-{YYYY}{MM}{DD}-{hh}{mm}{ss}`;
- папки скриншотов/видео, автостарт, курсор, звук, уведомления, задержка;
- видео: `video_quality_level`, `capture_input_audio_device_id`,
  `capture_output_audio_device_id`, `capture_camera_device_id`,
  `highlight_mouse_pointer`, `highlight_mouse_clicks`;
- редактор: `editor_pen_radius`, `editor_color`, `editor_available_colors`,
  `editor_default_element`.

Эти данные — конфигурация установленного экземпляра, а не содержимое
поставки; они использованы как спецификация поведения.

## Сопоставление возможностей

| Оригинал (наблюдение) | Клон |
|---|---|
| Снимок области, активного окна, монитора | `ScreenCaptureService` (GDI), `OverlayWindow`, `CroppedBitmap` |
| Редактор: 9 инструментов, цвета, толщина | `EditorWindow` + `DrawCanvas` (карандаш, линия, стрелка, прямоугольник, эллипс, текст, маркер, размытие, номер) |
| Undo/redo | стеки элементов `_undo`/`_redo` |
| Копировать/сохранить/печать | `ScreenshotSaver`, `Clipboard`, `PrintDialog` |
| Запись области, пауза, отмена, таймер | `RecordingService` (FFmpeg/gdigrab) + `RecordingControlWindow` |
| Выбор микрофона/системного звука | списки dshow-устройств, `amix` двух входов |
| Камера-оверлей | не реализовано |
| OCR, Ask AI, облако, лицензия | не реализовано |
| Глобальные клавиши в VK-формате | `HotkeyService` (`RegisterHotKey`, тот же формат) |
| Трей, меню, уведомления | `TrayService` (NotifyIcon) |
| Настройки (4 вкладки), автостарт, шаблоны | `SettingsWindow`, JSON в `%APPDATA%` |
| `JpegQualityLevelsProvider`, `VideoQualityLevelsProvider` | 4 пресета скриншотов (JPEG 80/92/97, PNG) и 5 уровней видео (CRF 30/23/18/15/12, аудио 128–320k), быстрые меню в трее |
| Редактор Lightshot-подобный: панель справа, действия внизу, перемещение объектов | `EditorWindow`: вертикальные инструменты, «Копировать/Сохранить/Сохранить как…/Печать/Закрыть», выбор/перемещение, отмена перемещения, `ColorDialog`, размер текста, горячие клавиши |
| Обрезка видео | `VideoEditorWindow` + `VideoTrimService` (FFmpeg, CRF 16) |

## Проверка реализации

- `dotnet build` — 0 ошибок, 0 предупреждений.
- `Скриншотер.exe --selftest`: захват 3840×1080, PNG 1,9 МБ, MP4
  640×480 H.264 длительностью ~3,3 с (FFmpeg 9.1).
- Интерактивные проверки: выделение области, редактор (стрелка/текст/
  прямоугольник/номер/размытие/undo), сохранение в исходном разрешении,
  запись с паузой/продолжением, скриншот окна Notepad, горячие клавиши,
  сохранение настроек.
- Конфликт клавиш: при запуске с занятым `Shift+PrintScreen` программа
  стартует без диалога ошибки, пишет причину в журнал и показывает
  уведомление; клик открывает вкладку «Горячие клавиши» со статусами
  «свободно/занято».
- Переназначение: `Ctrl+Alt+F10` назначен в настройках вместо
  `Ctrl+PrintScreen`; по новой клавише открылся выбор области и записался
  MP4 608×400 H.264 (~3,3 с).
- Поле горячей клавиши использует низкоуровневый хук: `PrintScreen` вводится
  и отображается, хотя занят/перехватывается системой; `F8` сохранён и затем
  открыл редактор скриншота. Окно настроек показывается поверх других окон,
  сохранение с занятой клавишей не блокируется.
- Запись области стартует сразу после отпускания мыши (без Enter), вокруг
  области остаётся красная/жёлтая рамка, а панель с таймером и кнопками-
  значками (пауза/стоп/отмена) размещается вне области; кадр видео не
  содержит рамку или панель.
- Запись всего экрана: MP4 3840×1080 H.264; панель центрируется внизу
  основного монитора.
- Качество: JPEG 97 — 701 КБ, PNG без потерь — 932 КБ для одного и того же
  кадра; видео «Максимальное» — ~5,3 Мбит/с, «Низкое» — ~1,2 Мбит/с.
- Редактор скриншота: инструмент `V` выделяет и перемещает объект, `Ctrl+Z`
  отменяет перемещение; рамка выделения не попадает в сохранённый файл.
- Редактор видео: тестовая запись 10 с обрезана по меткам 00:02–00:06;
  выход MP4 640×360 H.264/AAC ровно 4.00 с, исходник не изменён.
- Редактор скриншота для полного экрана: окно 1888×1008 в пределах рабочей
  области, изображение масштабировано целиком; нарисованная линия сохранена
  в исходном разрешении 1919×1039.
- Выделение области скриншота сразу открывает редактор после отпускания мыши;
  Enter и кнопка подтверждения больше не требуются.

## Как воспроизвести

1. Подключить REA MCP и выполнить `inspect_managed_artifact` для
   `C:\Program Files\Skrinshoter\Skrinshoter.exe`, затем
   `inspect_managed_members`.
2. Через `inspect_analysis_view` запросить `collection: "types"`,
   `"user_strings"`, `"attributes"`, `"resources"` у parent ID
   `ev_e140bced1401847f60815171e04a7e0e5bc9ae3f87f25537aa0bc6ce5766af3f`.
3. Сопоставить `#US`-строки, XAML-URI и имена типов (см. выше).
4. Прочитать `%LOCALAPPDATA%\Skrinshoter\settings.json` для фактических
   значений настроек.
