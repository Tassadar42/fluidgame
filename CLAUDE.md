# FluidGame — инструкция для AI-агента

Этот файл читается первым (Claude Code подгружает его сам; для других агентов есть `AGENTS.md`, он ссылается сюда).
Здесь — что за проект, как его собрать и проверить, правила, которые нельзя нарушать. Подробное устройство движка — в [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), игровые механики и управление глазами игрока — в [README.md](README.md).

## Что это
Коммерческая 2D-игра (вид сбоку, Windows, одиночная) вокруг симуляции жидкостей, тепла и воздуха. Unity **6000.3.29f1**, Direct3D11, вся физика — в compute-шейдерах на GPU. Сейчас это песочница: генерированный мир 2560×2880 единиц с паровым двигателем в центре, стройка, инструменты игрока (нагрев, захват, сбор, разбор), бур, клапаны, конвейеры, горение.
Ориентиры по жанру: Sandustry, Terraria, Simulario. Чужой код можно брать только под MIT/Apache/zlib (не GPL) — продукт закрытый. Ядро SPH сделано по мотивам Sebastian Lague Fluid-Sim (MIT).

Сцена `Assets/Scenes/Main.unity` пустая: `SandboxApp.Boot()` (`RuntimeInitializeOnLoadMethod`) создаёт всё из кода. Префабов, материалов Unity, текстур и аудиофайлов нет — иконки и звуки генерируются процедурно.

## Карта кода (≈7800 строк)
| Файл | Роль |
|---|---|
| `Assets/Scripts/SandboxApp.cs` | Точка входа (MonoBehaviour): создаёт системы, цикл `Update`, камера, ввод, отладочная панель (Z), инвентарь, **все автотесты** и разбор аргументов командной строки |
| `Assets/Scripts/FluidSim.cs` | Владелец всех GPU-буферов и порядка ядер `FluidSim.compute` (`Step`). API для остальных систем: `Paint`, `Collect`, `Heat`, `FillRect`, `BuildShape`, `Crumble`, `Deconstruct`, `Grab/Drop`, `ConvertCubes`, асинхронные чтения (`ReadRows`, `ReadCubes`, `ReadFlags`, `RequestStats`, `RequestProbe`) |
| `Assets/Scripts/Materials.cs` | `Mat` (id материалов), `MatProps` (параметры, зеркало HLSL-структуры), `MaterialDB.Build()` — таблица материалов, добыча (`Mine`), горение (`Burn`), реакции (`BuildReactions`) |
| `Assets/Resources/SimCommon.hlsl` | Общее для обоих шейдеров: id материалов, флаги, биты `CellFlags`, структуры `Particle`/`MatProps`/`Wheel`, шум, свечение |
| `Assets/Resources/FluidSim.compute` | Вся физика: SPH-частицы, сетка кубов, тепло, воздух, плавление, горение, порошки, конвейеры, клапаны, колёса, кисти, инструменты |
| `Assets/Resources/FluidRender.compute` + `Assets/Scripts/FluidRenderer.cs` | Рендер в окне вокруг камеры: сплат частиц, свет с тенями, вода/лава/пар, тонмаппинг, режимы температуры/воздуха |
| `Assets/Scripts/ScenePresets.cs` | Генерация мира и парового двигателя, сцена для видео |
| `Assets/Scripts/WheelSystem.cs` | Колёса/турбины: CPU-интегрирование вращения по импульсам с GPU, 8 тепловых секторов, поломка |
| `Assets/Scripts/BuildCatalog.cs` / `BuildUI.cs` | Каталог построек (разделы, маски форм 4×4, материалы) / меню стройки, призрак, установка, расход |
| `Assets/Scripts/PlayerTools.cs` | Нагрев, сбор (удары, трещины, обрушение дерева), захват, разбор, курсор |
| `Assets/Scripts/DrillSystem.cs` / `ValveSystem.cs` | Бур (рейсы головы, выгрузка) / клапаны (id, маски фильтров, панель настроек) |
| `Assets/Scripts/ToolIcons.cs`, `Gfx.cs`, `GameAudio.cs`, `GpuTimer.cs` | Процедурные иконки, OnGUI-рисование и осколки, синтез звуков, замер GPU-этапов (`-bench`) |
| `Assets/Editor/BuildScript.cs` | Сборка из командной строки и меню `FluidGame/Build Windows` → `Build/FluidSandbox.exe` |
| `Tools/build_and_test.ps1` | Сборка + автотест со скриншотами; `Tools/make_video.py` — монтаж ролика из кадров `-video` |

## Сборка и проверка
```powershell
.\Tools\build_and_test.ps1 -NoTest                       # только сборка (лог: Logs/build.log)
.\Tools\build_and_test.ps1                               # сборка + 40 с автотеста сцены двигателя
.\Tools\build_and_test.ps1 -Seconds 60 -Extra "-minetest -showui"
```
Unity по умолчанию ищется в `C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe`, иначе `-Unity <путь>`. Сборка в batchmode невозможна, пока этот же проект открыт в редакторе (Unity держит lock) — закрыть редактор или собирать из него.

Результат автотеста — `shots/log.txt` (строка в секунду: `alive`, количества материалов, `wheelRpm`, `inv`, `radT`, `bad=` и т.д.) и скриншоты `shots/shot_NNN.png`. **Скриншоты нужно смотреть** — большая часть багов визуальная. Флаги тестов (`-toolstest`, `-radtest`, `-objtest`, `-minetest`, `-firetest`, `-buildtest`, `-bench`, `-heatshots`, `-showui`, `-hidedebug`, `-showicons`) и ожидаемые значения описаны в README, раздел «Автотесты». Параметры без пересборки: `-set <Uniform> <v>`, `-matk <id> <k>`, `-matf <id> <поле> <v>`, `-view 0|1|2`, `-cam x y ppc`.

Регрессии, которые проверять после изменений физики:
- сцена двигателя без флагов: колесо крутится (`wheelRpm` ≈ 3), `bad=0/0` (NaN в температуре/воздухе);
- профильный тест затронутой системы (например `-firetest` для горения/клапанов, `-minetest` для инструментов/бура/конвейера, `-buildtest` → `stone=23 invStone=77`).

## Правила (важно)
1. **Синхронизация C# ↔ HLSL.** Id материалов — `Mat` в `Materials.cs` и `MAT_*` в `SimCommon.hlsl`. Поля `MatProps` и `Wheel` — одинаковый порядок и типы в C# и HLSL (буфер создаётся по `Marshal.SizeOf`). Биты `CellFlags` — `SimCommon.hlsl` и `BuildCatalog.Flag*` / `ValveSystem.Flags`. Меняешь одно — меняй другое.
2. **Без логики под конкретный материал.** Поведение задаётся классом (твёрдый куб, порошок, жидкость, газ, сыпучая частица) и параметрами в таблице. Новый материал = новая строка в `MaterialDB.Build()`, а не `if (mat == X)` в шейдере. Исключения единичны и уже есть (вода тушит горение и т.п.).
3. **Лимит D3D11: 8 UAV на ядро.** Поэтому многие буферы имеют read-only двойники (`CellMatR`, `CellFlagsR`, `HeatDeltaR`, …). Если ядро перестало компилироваться с «more than the 8» — переведи часть буферов на `StructuredBuffer`-вид.
4. **Нет синхронных чтений с GPU.** Только `AsyncGPUReadback` (результат через 1–3 кадра). Операции, чей результат нужен CPU (бур, захват), пишут счётчики в слоты `OpBuf`.
5. **Кодировка.** Файлы — UTF-8, в коде много русских строк UI. Не переписывать файлы через PowerShell 5.1 `Get-Content`/`Set-Content` — портит кириллицу. Редактировать инструментами редактирования или Python с `encoding="utf-8"`.
6. **Язык.** Тексты интерфейса — по-русски. Комментарии в коде — по-английски, коротко и про «зачем».
7. **Новые игровые функции** — в нижнюю панель (инструменты игрока / стройка), не в отладочную панель. Отличие «природный куб / построенный игроком» (`CELL_BUILT`) сохранять: природный даёт `yield` материала, построенный возвращается 1:1.
8. **Документация — часть изменения.** Поменял механику — обнови README (поведение для игрока) и, если затронута архитектура, `docs/ARCHITECTURE.md` и таблицу выше.

## Что в git не попадает
`Library/`, `Temp/`, `Logs/`, `UserSettings/`, `Build/`, `shots/`, `Backups/`, `*.csproj`, `*.sln` — всё пересоздаётся. `.meta`-файлы коммитить обязательно.
