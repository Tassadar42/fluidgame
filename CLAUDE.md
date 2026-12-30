# FluidGame — инструкция для AI-агента

Этот файл читается первым (Claude Code подгружает его сам; для других агентов есть `AGENTS.md`, он ссылается сюда).
Здесь — что за проект, как его собрать и проверить, правила, которые нельзя нарушать. Подробное устройство движка — в [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), игровые механики и управление глазами игрока — в [README.md](README.md).

**Что читать под задачу (экономит токены):**
- просьба словами игры («масс-драйвер», «жёлоб», «туман», «сделай ленту быстрее») → [docs/FEATURES.md](docs/FEATURES.md): словарь автора и таблица «что имеется в виду → где править». Оттуда сразу `grep` по названному методу, файлы целиком не читать;
- любая новая фича, ядро, рендер, тепло, огонь, механизм → **обязательно** [docs/KNOWHOW.md](docs/KNOWHOW.md): как надо и как не надо, бюджет кадра, чек-лист производительности;
- устройство движка, порядок ядер, рецепты «как добавить…» → нужный раздел [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md);
- вид, иконки, «что ещё не дорисовано» → [docs/VISUALS.md](docs/VISUALS.md): всё с черновым визуалом и где оно рисуется.

## Что это
Коммерческая 2D-игра (вид сбоку, Windows, одиночная) вокруг симуляции жидкостей, тепла и воздуха. Unity **6000.3.29f1**, Direct3D11, вся физика — в compute-шейдерах на GPU. Сейчас это песочница: генерированный мир 7680×2880 единиц с ровной площадкой в центре (паровой двигатель на ней — только в тестах и с `-engine`), обучение первым шагам, руды по глубине и богатые жилы, озёра, лава в глубине, дождь, стройка, инструменты игрока (нагрев, захват, сбор, ремонт, георадар, разбор), бур, клапаны, конвейеры, желоба, склады, лесопилка, смеситель, стекло, кирпич и бетон, питомник и лесник (выращивание деревьев), пневмотрубы, покупка участков земли, древесный уголь, заслонка, зеркала, охладитель, автоматика (датчики, логика, сигнальные провода), ядерный реактор из блоков (нейтроны, обогатитель, привод стержней), большая турбина, излучатель и фотоэлемент, разделитель с фильтром, перекрёсток лент, дозатор на ленте, литейная машина, дробилка, пушка доставки (продажа выстрелом на орбиту), сетка улучшений, электросеть с напряжением, потерями и трансформаторами, чертежи, режим «Инфо», цены построек, горение, плавильня из блоков, обзор под землёй.
Ориентиры по жанру: Sandustry, Terraria, Simulario. Чужой код можно брать только под MIT/Apache/zlib (не GPL) — продукт закрытый. Ядро SPH сделано по мотивам Sebastian Lague Fluid-Sim (MIT).

Сцена `Assets/Scenes/Main.unity` пустая: `SandboxApp.Boot()` (`RuntimeInitializeOnLoadMethod`) создаёт всё из кода. Префабов, материалов Unity, текстур и аудиофайлов нет — иконки и звуки генерируются процедурно.

## Карта кода (≈42000 строк)
| Файл | Роль |
|---|---|
| `Assets/Scripts/SandboxApp.cs` | Точка входа (MonoBehaviour): создаёт системы, цикл `Update`, камера, ввод, отладочная панель (Z), **все автотесты** и разбор аргументов командной строки |
| `Assets/Scripts/FluidSim.cs` | Владелец всех GPU-буферов и порядка ядер `FluidSim.compute` (`Step`). API для остальных систем: `Paint`, `Collect`, `Heat`, `FillRect`, `BuildShape`, `Crumble`, `Deconstruct`, `Grab/Drop`, `ConvertCubes`, асинхронные чтения (`ReadRows`, `ReadCubes`, `ReadFlags`, `RequestStats`, `RequestProbe`) |
| `Assets/Scripts/Materials.cs` | `Mat` (id материалов), `MatProps` (параметры, зеркало HLSL-структуры), `MaterialDB.Build()` — таблица материалов, добыча (`Mine`), горение (`Burn`), реакции (`BuildReactions`) |
| `Assets/Resources/SimCommon.hlsl` | Общее для обоих шейдеров: id материалов, флаги, биты `CellFlags`, структуры `Particle`/`MatProps`/`Wheel`, шум, свечение |
| `Assets/Resources/FluidSim.compute` | Вся физика: SPH-частицы, сетка кубов, тепло, воздух, плавление, горение, порошки, конвейеры, клапаны, колёса, кисти, инструменты |
| `Assets/Resources/FluidRender.compute` + `Assets/Scripts/FluidRenderer.cs` | Рендер в окне вокруг камеры: сплат частиц, свет с тенями, вода/лава/пар, тонмаппинг, режимы температуры/воздуха |
| `Assets/Scripts/WorldGen.cs` / `WorldConfig.cs` | Генерация мира по кубам (рельеф, озёра, порода, пещеры, жилы, деревья) / её настройки: `Assets/StreamingAssets/world.json`, перечитывается по «Новый мир» |
| `Assets/Scripts/Weather.cs` | Дождь: таймер, проход тучи, сколько капель (`RainK`); передаёт в симуляцию настройки испарения |
| `Assets/Scripts/Springs.cs` | Родники на дне озёр: устье свободно, держится за землю; аура медленного испарения |
| `Assets/Scripts/Thunder.cs` | Гроза (часть `Weather`): удары, выбор цели (`Target`), нагрев, молния, гром; `StormTest.cs` — `-stormtest` |
| `Assets/Scripts/ScenePresets.cs` | Загрузка мира в симуляцию (`Landscape` — обычный старт, `SteamEngine` — с двигателем), сцена для видео |
| `Assets/Scripts/WheelSystem.cs` | Колёса/турбины (большая — `rows` 4, `Big…`): список, 8 тепловых секторов, поломка; вращает их ядро `WheelK`, угол и обороты читаются обратно |
| `Assets/Scripts/GameClock.cs` / `GameSettings.cs` | Часы мира (такт 1/60 с, пауза, ×1–×3) / настройки игрока в `settings.json` |
| `Assets/Scripts/Hud.cs` / `GameMenu.cs` | Размер панелей (`Ui`), столбик инструментов, виды, время / меню, настройки, клавиши |
| `Assets/Scripts/BuildCatalog.cs` / `BuildUI.cs` | Каталог построек (разделы, маски форм 4×4, материалы, цены и скорости — `Option`) / меню стройки, призрак, заказ и замена, палитра |
| `Assets/Scripts/BuildLine.cs` | Часть `BuildUI`: прямые линии (`Run`: ленты, желоба, балки) — протяжка, пересечения (`Plan`), заказ (`PlaceRun`), прилипание линий, форм и механизмов; `CubeView` — копия строк мира на CPU |
| `Assets/Scripts/BeltPath.cs` / `BeltRoute.cs` | Лента по точкам: поиск пути (`BeltSearch`) / клики, прилипание, призрак, заказ (часть `BuildUI`) |
| `Assets/Scripts/BeltSwap.cs` | Замена материала готовой ленты: вся или кусок (часть `BuildUI`) |
| `Assets/Scripts/Doser.cs` | Дозаторы `DoserSystem`: накладки на ленту, норма в секунду (`DoseK`), вид, панель, постройка |
| `Assets/Scripts/Tubes.cs` / `Tubing.cs` | Пневмотрубы `TubeSystem`: груз, ток, вид, сохранение / постройка по точкам (часть `BuildUI`) |
| `Assets/Scripts/Land.cs` | Участки земли: чьи, цена, окно покупки, затенение; запрет стройки — `BuildUI.OnForeign` |
| `Assets/Scripts/Forester.cs` | Лесник (часть `MachineSystem`): коробка с деревом внутри, крюк, буферы, ряд вплотную — одно здание |
| `Assets/Scripts/Construction.cs` | Стройплощадки (`Site`: оплата со складов, крюком и трубой, отмена, замена) и рынок (`Market`: спрос, общие лимиты, монеты, вехи, минута до выстрела) |
| `Assets/Scripts/Upgrades.cs` (тест — `WebTest.cs`) | Улучшения: узлы сетки и что они дают (`Upgrades`), пятно сбора (`MineShape`), экран (`UpgradeScreen`) |
| `Assets/Scripts/Launcher.cs` / `ShotLanes.cs` | Пушка доставки (часть `MachineSystem`: груз, выстрел, отрисовка) / путь снаряда при стройке (часть `BuildUI`) |
| `Assets/Scripts/Blueprints.cs` / `InfoOverlay.cs` | Чертежи (часть `BuildUI`) / режим «Инфо» (Tab): карточки значков над постройками |
| `Assets/Scripts/BlockTip.cs` | Карточка под курсором: что это, температура, что можно сделать, плавление и горение |
| `Assets/Scripts/Alerts.cs` / `AlertPanel.cs` | Журнал событий: `Tell` (случилось), `Trouble` (длится), важность и звук / строки справа внизу, история, свет у края экрана |
| `Assets/Scripts/Watch.cs` | Что горит из построенного и где вода мешает лентам (зоны из `StatsCells`) → журнал, рамки, скорость ×1 |
| `Assets/Scripts/StorageView.cs` / `BlockArt.cs` | Склад кубиками: раскладка для рисунка, крюка и карточки / вид сыпучего кубика |
| `Assets/Scripts/PlayerTools.cs` | Нагрев, сбор (удары, трещины, обрушение дерева), захват, разбор, курсор |
| `Assets/Scripts/OreRadar.cs` (тест — `OreRadarTest.cs`) | Георадар (часть `PlayerTools`): список руд, направления к ближайшей обычной и богатой залежи, перезарядка. Прежний — `Radar.cs`, `RadarTest.cs`, выключен (`#if OLD_RADAR`), автор может к нему вернуться |
| `Assets/Scripts/Bodies.cs` / `Repair.cs` | Корпус машины, бура, клапана: сколько потерял, когда гибнет (сгорел, расплавился) / инструмент «Ремонт» (часть `PlayerTools`) |
| `Assets/Scripts/DrillSystem.cs` / `ValveSystem.cs` | Бур (рейсы головы, чаша с выходами на ленты) / клапаны (id, маски фильтров, панель настроек) |
| `Assets/Scripts/MachineSystem.cs` | Склад, лесопилка, литейная машина и пушка доставки: содержимое на CPU, общий запас складов и возврат сырья, порты в стенах (ядро `PortK`: вход с ленты, выход на ленту, фильтры), рецепты (`Recipes`), крафт, приём расплава (`SinkK`), гибель от огня (`CheckBodies`), захват внутрь, разбор, панели |
| `Assets/Scripts/Planter.cs`, `Trees.cs`, `Splitter.cs`, `Crossing.cs`, `Crusher.cs` | Части `MachineSystem`: прежний лесник, скрыт из меню (лебёдка, посадка, рубка, чаша), рост дерева (`TreeGrowth`), разделитель с фильтром (два выхода I/II), перекрёсток двух потоков (4 варианта по R), дробилка (бункер, рецепты `Recipes.Crusher`, два выхода) |
| `Assets/Scripts/Mirrors.cs` / `Cooler.cs` / `Gate.cs` | Части `MachineSystem`: массив зеркал (`SunK`), охладитель (`CoolK`), заслонка (`GateK`, тянется мышью) |
| `Assets/Scripts/Drive.cs` / `Enricher.cs` | Части `MachineSystem`: привод (`DriveK`, возит построенные блоки, тянется мышью) / обогатитель урана |
| `Assets/Scripts/Mixer.cs` (тест — `MixTest.cs`) | Часть `MachineSystem`: смеситель — вода и сырьё в жидкость и два продукта, сортировка выходов (`SortedLets`) / `-mixtest [mix\|site\|dry\|fire\|concrete\|leak\|walls\|cast]` |
| `Assets/Scripts/Signals.cs` / `SignalArt.cs` / `Signaling.cs` | Автоматика `SignalSystem`: приборы, провода, что кому велено (`Tell`), датчики (`SenseK`) / вид, панели / постройка (часть `BuildUI`) |
| `Assets/Scripts/Docking.cs` | Часть `MachineSystem`: машины вплотную друг к другу, клапан между ними, вход из чаши бура и лесника |
| `Assets/Scripts/Undo.cs` / `Reach.cs` | Ctrl+Z, последняя постройка (часть `BuildUI`) / куда крюк высыпает груз: связные свободные кубы от курсора |
| `Assets/Scripts/PowerSystem.cs` / `Wiring.cs` | Электричество: сети, динамо на колёсах, провода, опоры и выключатели заднего слоя, вид «Ток» / их постройка (часть `BuildUI`) |
| `Assets/Scripts/PowerGrid.cs` / `Transformers.cs` | Часть `PowerSystem`: ступени напряжения, точный расчёт тока и потерь (`Solve`), нагрев и плавление проводов, «не та ступень» / трансформатор (часть `MachineSystem`) |
| `Assets/Scripts/Deposits.cs` / `Wells.cs` | Залежи (порода с жидкостью: число, а не частицы; `Fluid` — бак по слоям) / скважина (часть `MachineSystem`) |
| `Assets/Scripts/Hydraulics.cs` | Часть `PipeSystem`: напор в узлах (`Solve`), сообщающиеся сосуды, движение порций (`Carry`), почему стоит (`Why`) |
| `Assets/Scripts/PipeSystem.cs` / `PipeArt.cs` / `Piping.cs` / `Intakes.cs` | Трубы, насосы, вентили: сеть, порции (`Slug`), порты механизмов (`FluidPort`) / вид, панель, сохранение / постройка (часть `BuildUI`) / забор жидкости из кубов мира |
| `Assets/Scripts/PipeHeat.cs` | Часть `PipeSystem`: трубы, насосы и вентили плавятся от горячей жидкости |
| `Assets/Scripts/Refinery.cs` | Нефтяная колонна (нефть, мазут второй раз с коксом), горелка (части `MachineSystem`), пламя и тепло кипения — ядро `FlameK` |
| `Assets/Scripts/Wind.cs` / `Arcs.cs` (тесты — `ArcTest.cs`) | Части `MachineSystem`: ветер и ветряк / рубильник, проводящие кубы, дуга (`ArcK`), электроды из кокса и графита |
| `Assets/Scripts/Photo.cs` (тест — `PhotoTest.cs`) | Часть `MachineSystem`: излучатель и фотоэлемент, ток из света (`ShineK`); `Generator` — общий предок ветряка и фотоэлемента |
| `Assets/Scripts/LampSystem.cs` | Лампы: топливо со складов, погасшая — план, свет (`LampK`) и тепло (`LampHeatK`) |
| `Assets/Scripts/Clips.cs` | Ролики подсказок: показ листа кадров (`Films`), сцены и съёмка (`Scenes`, `-clip`); новая постройка добавляет сюда ролик, правила — [docs/CLIPS.md](docs/CLIPS.md) |
| `Assets/Scripts/Guide.cs` / `GuideTest.cs` | Обучение: цепочки шагов (`MakeChains`: текст, когда готово, что подсветить), стрелка в мире / `-guidetest` |
| `Assets/Scripts/SaveSystem.cs` / `SaveFile.cs` / `FluidSimSave.cs` / `SaveParts.cs` | Сохранения: когда и куда / формат `.fgs` и `ISaved` / снимок мира на GPU / что пишет каждая система. **Новое состояние мира обязано попасть сюда** |
| `Assets/Scripts/LogisticsTest.cs` / `MetalTest.cs` / `DoserTest.cs` / `PowerTest.cs` / `GridTest.cs` / `PipeTest.cs` / `OilTest.cs` | Автотесты `-logitest` / `-metaltest` / `-dosetest` / `-powertest` / `-gridtest` / `-pipetest`, `-welltest` / `-oiltest`, `-columntest` (части `SandboxApp`); `UiTest.cs` — `-uitest`, все панели и меню; `LightTest.cs`, `LampTest.cs` — `-lighttest`, `-lamptest`, `-cavetest`; `SaveTest.cs`, `SaveWorlds.cs` — `-savetest`, `-savebench`, миры для проверок |
| `Assets/Scripts/VesselTest.cs` | Автотест `-vesseltest`: сообщающиеся сосуды, башня, фонтан, вентили, сифон |
| `Assets/Scripts/RouteTest.cs` / `TubeTest.cs` / `ForesterTest.cs` / `LandTest.cs` | Автотесты `-routetest` (лента по точкам) / `-tubetest` / `-foresttest` / `-landtest` |
| `Assets/Scripts/JumpTest.cs` | Автотест `-jumptest`: груз на лентах и числа в машинах не прыгают туда-сюда |
| `Assets/Scripts/DockTest.cs` / `RockTest.cs` / `SpringTest.cs` / `MeltTest.cs` / `CrushTest.cs` | Автотесты `-docktest` (вплотную, скорость лент, прямые стены) / `-rocktest` (породы: бур, кирка, тепло, молния) / `-springtest` (родники) / `-melttest` (плавление корпусов, ремонт) / `-crushtest` (дробилка, бур в песке) |
| `Assets/Scripts/CharTest.cs` / `GrowTest.cs` / `DeviceTest.cs` / `SignalTest.cs` | Автотесты `-chartest` (древесный уголь) / `-growtest` (питомник, большой бур) / `-suntest`, `-cooltest`, `-gatetest` / `-signaltest` (автоматика) |
| `Assets/Scripts/DrillTest.cs` | Автотест `-drilltest`: бур на неровной земле и богатой жиле, сколько берёт за рейс |
| `Assets/Scripts/DriveTest.cs` / `ReactorTest.cs` / `TurbineTest.cs` | Автотесты `-drivetest` (привод) / `-reactortest [heaps\|limit\|rods\|boil\|spent\|enrich\|plant]` (реактор, обогатитель, целая станция) / `-bigtest` (большая турбина рядом с обычной) |
| `Assets/Scripts/BoilTest.cs` | Автотест `-boiltest [big\|pots\|light]`: сколько тока выходит из одной загрузки дров, угля, урана; `light` — турбина против фотоэлементов |
| `Assets/Scripts/AlertTest.cs` / `WatchTest.cs` / `HeapTest.cs` / `FuelTest.cs` / `CycleTest.cs` | Автотесты `-alerttest` (журнал) / `-alarmtest`, `-floodtest` (пожар, вода на лентах) / `-heaptest` (огонь внутри кучи) / `-fueltest` (сколько тепла даёт построенное из дерева) / `-cycletest` (ферма на своих ветках) |
| `Assets/Scripts/PointTest.cs` / `LeakTest.cs` | Автотесты `-pointtest` (трубы и провода по точкам, замена ленты, размер разбора, копирование) / `-leaktest` (пар не проходит сквозь стены; `-steammap` — где пар в сохранении) |
| `Assets/Scripts/EarthTest.cs` / `LavaTest.cs` / `SeedTest.cs` | Автотесты `-earthtest` (земля твёрдая, пока не раскопана; новый мир не осыпается) / `-lavatest` (озёра лавы, горячее в крюке и трубах) / `-seedtest <n>` (n случайных миров) |
| `Assets/Scripts/FlowTest.cs` | Автотест `-flowtest`: струя из-под столба жидкости, вязкость, плеск |
| `Assets/Scripts/SetTest.cs` | Автотест `-settest`: расплавы застывают в воде и не кипятят озеро, песок в стекло, литейная с разными расплавами, призраки над землёй |
| `Assets/Scripts/DensityTest.cs` / `HeatTest.cs` | Автотесты `-densitytest` (клапаны, что тонет и всплывает, слои жидкостей) / `-heattest` (жар через воздух и стены) |
| `Assets/Scripts/ToolIcons.cs`, `Gfx.cs`, `GameAudio.cs`, `GpuTimer.cs` | Процедурные иконки, OnGUI-рисование и осколки, синтез звуков, замер GPU-этапов (`-bench`) |
| `Assets/Editor/BuildScript.cs` | Сборка из командной строки и меню `FluidGame/Build Windows` → `Build/FluidSandbox.exe` |
| `Tools/run_player.ps1` | Запуск готовой игры для проверки без смены фокуса: невидимый рабочий стол, ожидание, лимит времени |
| `Assets/Scripts/Remote.cs` / `Tools/remote.py` | Игра по командам из файла (`-remote <папка>`): плейтест без мыши автора; `Input` в игре — свой класс, `UnityEngine.Input` напрямую не звать, матрицу GUI ставить через `Ui.Matrix` |
| `Tools/build_and_test.ps1` | Сборка + автотест со скриншотами; `Tools/make_video.py` — монтаж ролика из кадров `-video`; `Tools/make_clips.ps1` — переснять ролики подсказок; `Tools/make_saves.ps1` — заново записать миры для проверок |

## Сборка и проверка
```powershell
.\Tools\build_and_test.ps1 -NoTest                       # только сборка (лог: Logs/build.log)
.\Tools\build_and_test.ps1                               # сборка + 40 с автотеста сцены двигателя
.\Tools\build_and_test.ps1 -Seconds 60 -Extra "-minetest -showui"
```
**Тест не должен забирать фокус у автора** — он в это время работает за тем же компьютером. Игру для любой проверки (автотест, скриншоты, плейтест по флагам, проверка новой фичи) запускать только через `Tools/run_player.ps1`; `build_and_test.ps1`, `make_clips.ps1` и `make_saves.ps1` уже идут через него. Окно живёт на отдельном невидимом рабочем столе Windows, скриншоты и лог — как обычно:
```powershell
.\Tools\run_player.ps1 "-autotest 60 -fast -minetest -showui -shotdir C:\repo\FluidGame\shots\mine" -Timeout 120
```
Не запускать `FluidSandbox.exe` напрямую и через `Start-Process`. Обычное окно (`-Show`) — только когда в игре надо кликать мышью или автор хочет посмотреть сам; перед этим предупредить его и дождаться согласия.

Unity по умолчанию ищется в `C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe`, иначе `-Unity <путь>`. Сборка в другую папку, если игра из `Build/` запущена: `-executeMethod BuildScript.BuildWindows -out Build/test`. Сборка в batchmode невозможна, пока этот же проект открыт в редакторе (Unity держит lock) — закрыть редактор или собирать из него.

Результат автотеста — `shots/log.txt` (строка в секунду: `alive`, количества материалов, `wheelRpm`, `inv`, `radT`, `bad=` и т.д.) и скриншоты `shots/shot_NNN.png`. **Скриншоты нужно смотреть** — большая часть багов визуальная. Флаги тестов (`-toolstest`, `-radtest`, `-objtest`, `-densitytest`, `-flowtest`, `-heattest`, `-minetest`, `-firetest`, `-storetest`, `-econtest`, `-upgradetest`, `-linetest`, `-routetest`, `-tubetest`, `-foresttest`, `-landtest`, `-logitest`, `-jumptest`, `-metaltest`, `-buildtest`, `-burntest`, `-smelttest`, `-steeltest`, `-dosetest`, `-powertest`, `-gridtest`, `-dynamo`, `-pipetest`, `-vesseltest`, `-welltest`, `-oiltest`, `-columntest`, `-stormtest`, `-storm`, `-webtest`, `-farmtest`, `-worldtest`, `-laketest`, `-evaptest`, `-tiptest`, `-uitest`, `-lighttest`, `-lamptest`, `-cavetest`, `-guidetest`, `-alerttest`, `-alarmtest`, `-floodtest`, `-heaptest`, `-fueltest`, `-cycletest`, `-docktest`, `-rocktest`, `-springtest`, `-melttest`, `-crushtest`, `-drilltest`, `-chartest`, `-growtest`, `-suntest`, `-cooltest`, `-gatetest`, `-signaltest`, `-earthtest`, `-lavatest`, `-radartest`, `-pointtest`, `-leaktest`, `-steammap`, `-windtest`, `-arctest`, `-mazuttest`, `-plastictest`, `-alutest`, `-drivetest`, `-reactortest`, `-boiltest`, `-phototest`, `-bigtest`, `-bigwheel`, `-bigk`, `-settest`, `-mixtest`, `-seedtest`, `-seed`, `-untildone`, `-clip`, `-savetest`, `-savebench`, `-makesaves`, `-load`, `-fast`, `-bench`, `-pauseat`, `-heatshots`, `-showui`, `-hidedebug`, `-showicons`, `-remote`) и ожидаемые значения описаны в README, раздел «Автотесты». Параметры без пересборки: `-set <Uniform> <v>`, `-matk <id> <k>`, `-matf <id> <поле> <v>`, `-view 0|1|2|3`, `-cam x y ppc`.

**Какие тесты запускать.** После правки — только те, на которые она могла повлиять: сам тест новой функции и профильные тесты систем, чей код или числа тронуты. Что затронуто, решать самому по коду: кто зовёт изменённый метод, читает изменённое поле, стоит в тех же сценах; в ответе назвать, что проверено и что нет. **Весь набор прогонять только по прямой просьбе автора** («сделай полный регресс-тест»). Список ниже — справочник «система → её тест», а не перечень на каждый раз.

Что чем проверяется:
- сцена двигателя без флагов: колесо крутится (`wheelRpm` ≈ 4), `bad=0/0` (NaN в температуре/воздухе);
- профильный тест затронутой системы (например `-firetest` для горения/клапанов, `-minetest` для инструментов/бура/конвейера, `-storetest` для склада/лесопилки/портов, `-econtest` для цен/стройплощадок/замены/пушки доставки, `-upgradetest` для улучшений/вех/пути снаряда/жидкостей в захвате/чертежей, `-foresttest` и `-farmtest` для лесника, питомника, чаш и разделителя, `-routetest` для лент по точкам и поиска пути, `-tubetest` для пневмотруб, `-landtest` для участков и любой новой постройки, `-linetest` для линий/пересечений/прилипания, `-logitest` для построек поверх лент/перекрёстка/выходов без лент/Ctrl+Z/клапана на ленте/отпускания крюка, `-jumptest` для движения по лентам и осыпания, `-buildtest` → `stone=23 storeGravel=94`, `-worldtest` для жил, богатых жил и бура на них, `-laketest` для озёр и дождя, `-evaptest` для испарения и температуры по глубине, `-savetest` для любого нового состояния мира (кубы, списки, счётчики), `-metaltest` для плавления, сплава и добычи застывшего металла, `-burntest` для пожаров и литейной машины, `-heaptest` для горения куч, `-fueltest` для пожаров построек и цены куба (`BuildShape(…, paid)`), `-alerttest`, `-alarmtest` и `-floodtest` для журнала, тревоги и всего, что в него пишет, `-smelttest` и `-heattest` для тепла и плавки, `-settest` для застывания, стекла, литейной и прилипания механизмов, `-docktest` для машин вплотную, скорости лент и протяжки стен, `-rocktest` для пород, `-mixtest` (по частям) для смесителя, глины, кирпича, бетона, стекла из смеси и воздуха у клапанов, `-springtest` для родников, `-melttest` для плавления корпусов, выхода металла и ремонта, `-crushtest` для дробилки, `-drilltest` для того, что и сколько берёт бур, `-chartest`, `-columntest` и `-smelttest` вместе для любых правок горения, `-growtest` для питомника и большого бура, `-suntest`, `-cooltest` и `-gatetest` для зеркал, охладителя и заслонки, `-signaltest` для автоматики и всего, что умеет выключаться, `-earthtest`, `-lavatest` и `-seedtest 40` для генерации мира, `-radartest` для георадара, `-cavetest` и `-lighttest` для обзора под землёй, `-pointtest` для всего, что строится по точкам, замены лент, разбора и копирования, `-leaktest` для пара и всего, что двигает частицы у стен, `-dosetest` для дозаторов и лент, `-alarmtest melt` для тревоги о плавлении, `-bigtest makes` для материалов турбин, `-powertest` и `-gridtest` для электричества (с ними `-arctest`, `-windtest`, `-reactortest enrich`, если тронуты ступени или аккумуляторы), `-windtest` для ветряка, `-phototest` (по частям) и `-boiltest light` для излучателя и фотоэлемента, `-arctest` и `-alutest` для дуги, электродов и алюминия, `-drivetest` для привода, `-reactortest` (все шесть сцен и `plant`) для реактора, графита и обогатителя, `-bigtest` и `-dynamo 2 -bigwheel` для большой турбины, `-mazuttest` для колонны и графита, `-plastictest` для газов, реакций и пластика, `-dynamo 2` (4–6 прогонов рядом со старой сборкой) для пара, `-boiltest` (все три сцены), `-suntest boil 4 14 6` и `-plastictest` для теплоты воды и кипения, `-pipetest`, `-vesseltest`, `-welltest` и `-oiltest` для труб, напора и вентилей, `-oiltest` и `-columntest` для нефти и любых правок топлива, `-densitytest` для частиц, порошков в жидкости и клапанов, `-flowtest` для сил между частицами, вязкости и напора);
- скорость: `-bench` до и после, если тронуты ядра или рендер (бюджет — в `docs/KNOWHOW.md`).

## Правила (важно)
1. **Синхронизация C# ↔ HLSL.** Id материалов — `Mat` в `Materials.cs` и `MAT_*` в `SimCommon.hlsl`. Поля `MatProps` и `Wheel` — одинаковый порядок и типы в C# и HLSL (буфер создаётся по `Marshal.SizeOf`). Биты `CellFlags` — `SimCommon.hlsl` и `BuildCatalog.Flag*` / `ValveSystem.Flags`. Меняешь одно — меняй другое.
2. **Без логики под конкретный материал.** Поведение задаётся классом (твёрдый куб, порошок, жидкость, газ, сыпучая частица) и параметрами в таблице. Новый материал = новая строка в `MaterialDB.Build()`, а не `if (mat == X)` в шейдере. Исключения единичны и уже есть (вода тушит горение и т.п.).
3. **Лимит D3D11: 8 UAV на ядро.** Поэтому многие буферы имеют read-only двойники (`CellMatR`, `CellFlagsR`, `HeatDeltaR`, …). Если ядро перестало компилироваться с «more than the 8» — переведи часть буферов на `StructuredBuffer`-вид.
4. **Нет синхронных чтений с GPU.** Только `AsyncGPUReadback` (результат через 1–3 кадра). Операции, чей результат нужен CPU (бур, захват), пишут счётчики в слоты `OpBuf`.
5. **Кодировка.** Файлы — UTF-8, в коде много русских строк UI. Не переписывать файлы через PowerShell 5.1 `Get-Content`/`Set-Content` — портит кириллицу. Редактировать инструментами редактирования или Python с `encoding="utf-8"`.
6. **Язык.** Тексты интерфейса — по-русски. Комментарии в коде — по-английски, коротко и про «зачем».
7. **Новые игровые функции** — в столбик инструментов, кнопки видов или меню стройки, не в отладочную панель. Отличие «природный куб / построенный игроком» (`CELL_BUILT`) сохранять: природный даёт `yield` материала, построенный возвращает свою цену (`MachineSystem.Refund`: на склад, где такое уже есть, иначе на землю).
8. **Документация — часть изменения.** Поменял механику — обнови README (поведение для игрока), строку в `docs/FEATURES.md` и, если затронута архитектура, `docs/ARCHITECTURE.md` и таблицу выше. Наступил на грабли или нашёл удачный приём — допиши в `docs/KNOWHOW.md` с причиной и числом. Добавил или перерисовал что-то видимое (постройка, материал, иконка, эффект, панель) — строка с ☐ в `docs/VISUALS.md`; ☑ ставится только по слову автора.
9. **Производительность — часть фичи.** Узкое место — видеокарта. Работа по всему миру каждый кадр, синхронные чтения и шум в каждом пикселе без ранней проверки не допускаются; чек-лист — `docs/KNOWHOW.md` §1.

## Что в git не попадает
`Library/`, `Temp/`, `Logs/`, `UserSettings/`, `Build/`, `shots/`, `Backups/`, `*.csproj`, `*.sln` — всё пересоздаётся; `Playtest/` и `docs/PROGRESS.md` — локальные записи, на сборку не влияют. `.meta`-файлы коммитить обязательно.
