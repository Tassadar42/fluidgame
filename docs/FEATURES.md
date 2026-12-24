# Карта фич: что имеет в виду автор → где править

Читать **первым**, если просьба сформулирована словами игры («масс-драйвер», «жёлоб», «туман»), а не именами файлов. Найди строку, открой только названные места (`grep` по имени метода, файлы целиком не нужны). Поведение глазами игрока и числа — в [README](../README.md), устройство движка — в [ARCHITECTURE](ARCHITECTURE.md), как не испортить скорость и физику — в [KNOWHOW](KNOWHOW.md).

Сокращения: `MS` = `MachineSystem.cs`, `BC` = `BuildCatalog.cs`, `App` = `SandboxApp.cs`, `sim` = `FluidSim.compute`, `ren` = `FluidRender.compute`.

## Словарь автора
| Говорит | Имеет в виду |
|---|---|
| кубик, маленький блок | куб сетки = 2×2 единицы (`FluidSim.Cube`) |
| строительный блок, блок, квадрат | форма 4×4 куба (`BuildCatalog.N`); сетки у стройки нет, позиции — в кубах |
| прилипание | `BuildUI.Snap` (C): `FindAnchor`/`SnapEnd` для линий, `SnapPos` для форм и механизмов (`BuildLine.cs`) |
| подсветка входов и выходов (выбрана лента или платформа) | `BuildUI.DrawTargets`/`DrawTarget`; места — `MS.Feet`, `MS.Cup`, `ValveSystem.Outlet` |
| протянуть ленту, линия | `Run` + `BuildUI.RunTo` (по мыши) → `PlaceRun` (заказ), `BuildLine.cs` |
| ленты пересекаются, наезжают | `BuildUI.Plan` (`Judge`, `InLane`): наклонная цела, горизонтальная уступает; подъём груза — `BELT_CLIMB` в `ConveyorK` |
| радиус сбора, пятно добычи | `MineShape` (`Upgrades.cs`): кольца `Rings`, уровень → клетки |
| магазин, орбитальная пушка, масс-драйвер | `MachineKind.Launcher`, `Launcher.cs`; спрос и таймер — `Market` (`Construction.cs`) |
| путь снаряда, траектория пушки | `MS.Lane`; проверки и подсветка при стройке — `ShotLanes.cs` |
| улучшения, сетка, паутина, науки | `Upgrades.cs`: узлы — строки `Add` в конструкторе `Upgrades`, экран — `UpgradeScreen` |
| вехи, прогресс-бар трат | `Market.Milestones`, рисует `UpgradeScreen.DrawTop` |
| режим Tab, инфо, значки над постройками | `InfoOverlay.cs`: `Describe` — что показать, `Card` — чем |
| карточка блока, поп-ап под курсором, что за блок | `BlockTip.cs`: `Describe` и `Action` — что написано, `Update` — когда видна, `Place` — где стоит; данные — ядро `Probe` (`sim`) |
| чертёж | `Blueprint`, `Blueprints.cs`: `Capture`, `PrintBlocked`, `PlacePrint` |
| бревно, доска, щебень, слиток, пепел | сыпучий куб-порошок (`Solid\|Powder`): падает, едет по ленте, лежит на складе. 1 куб = 1 штука |
| дерево, камень (о постройке) | твёрдый материал; платят за него сыпучим `MaterialDB.ItemOf`: дерево — брёвнами, камень — щебнем, железо, медь, олово, бронза — слитками |
| захват, крюк, подобрать | `PlayerTools.Tool.Grab` (G); вместимость — `Upgrades.HandCapacity`; жидкости — `GrabFluidK`/`DropFluidK`; отпускание — `PlayerTools.LetGo` |
| сбор, долбёжка, копать, кирка/топор | `Tool.Mine` (Q): удары по **природному** и по застывшему расплаву; что во что рассыпается — `Mine(...)` в конце `MaterialDB.Build` |
| разбор, снести | `Tool.Deconstruct` (X): только **построенное**, с возвратом цены |
| нагрев, поджечь | `Tool.Ignite` (E); что зажигает уровень — `Upgrades.HeatCaps`, `HeatClicks`; цены — узел `heat` (`costs`) |
| эффективность 50 %/75 % | `Option.speed` постройки в `BC`; у лент — `beltSpeed` материала |
| бойлер, котёл, паровой двигатель | стартовая сцена `ScenePresets.SteamEngine` |
| плавильня | **не здание**: постройка игрока из камня, клапанов, лент и желобов, плавит физикой. Пример — `App.SmeltTest` |
| литейная машина, выплавка/формовка слитков | `MachineKind.Caster` |
| лесник, машина для деревьев, лебёдка | `MachineKind.Planter` (`Planter.cs`), дерево — `TreeGrowth` (`Trees.cs`) |
| питомник, саженцы | `MachineKind.Nursery`, `Mat.Sapling`, корпус 4×2 и порты `SawPorts`, отрисовка `DrawNursery` |
| разделитель, развилка, I и II | `MachineKind.Splitter` (`Splitter.cs`), I — нижний выход, II — верхний |
| перекрёсток, крест-накрест | `MachineKind.Crossing` (`Crossing.cs`): варианты R — `CrossPorts`, `Machine.turn` |
| поставить поверх ленты, заменить блоки | `BuildUI.GoesOver`/`Replaceable`/`ClearUnder`; клапан вровень с лентой — `LevelBelt`, `Valve.belt` |
| отмена, Ctrl+Z | `Undo.cs`: `Deed` — последнее действие, `Undo`, `PutBack` |
| стрелка на клапане | `ValveCubes` и стрелка с боковыми полосами для фильтра в `ShadeSolid` (`ren`), направление — `ValveDir` |
| груз высыпался за стену, крюк в узком месте | `Reach.Find` — свободные связные кубы, `FluidSim.DropInto` кладёт по маске |
| дырка в начале жёлоба или ленты | `BuildUI.Grip` (откуда начинается линия), `branch` в `Plan` |
| чаша, буфер бура или лесника | настоящие кубы в мире: `DrillSystem.Bowl`, `MS.PlanterBowl`; кладёт `FluidSim.DropIn`, на ленту берёт `PortK` (`\|16`) |
| расплав, плавленая медь | частицы `Mat.Molten*` |
| бронзовый лом | `Mat.BronzeScrap`: только из разбитой застывшей бронзы, в мире его нет |
| бронза, сплав, пропорция 3:1 | `Alloy` в `MaterialDB.BuildReactions`; перемешивание — `MeltStir` (`CalcForces`) |
| железо | `Mat.Metal` (id старый), расплав `Mat.MoltenMetal`; слова «металл» в интерфейсе нет |
| жёлоб (скрыт из меню) | `hidden = true` у двух строк в `BuildCatalog`; убрать — вернутся |
| засор, пробка в жёлобе | расплав, застывший в `Mat.Copper` и т.п.; выбивается «Сбором» |
| жила, пласт, вкрапление руды | `WorldGen.Place`/`Grow`; глубины, размеры, частота — `world.json` (`WorldConfig`) |
| богатая жила, истинная, сверкающая | флаг `CELL_RICH` на кубах обычной руды; плавление — заглушка `RICH_MELT`/`RichMeltT` (9999); остаток — `DrillSystem.RichLeft`; блёстки — `ShadeSolid` (`ren`) |
| дождь, туча, стена дождя | `Weather.cs` (когда, где, сколько), `RainK` (`sim`, капли), `RainOver`/`SkyColor` (`ren`, вид) |
| озеро, пруд | `WorldGen.Dig` (чаша в низине), вода — `ScenePresets.FillLakes` |
| конфиг мира | `Assets/StreamingAssets/world.json`, перечитывается по F5 |
| туман войны, обзор, глубина | видимость в толще грунта, `RevealK` |
| отладочная панель, панель слева | `App.DrawDebugPanel` (Z); новое для игрока туда **не** добавлять |
| нижняя панель, меню стройки | `BuildUI.Draw`, кнопки инструментов — `App.DrawToolButtons` |
| описание справа, карточка материала | `BuildUI.MaterialInfo` |

## Ресурсы и материалы
| Что | Где |
|---|---|
| Любое свойство материала (плавление, горение, плотность, цвет) | строка в `MaterialDB.Build` (`Materials.cs`) |
| Температура горения, сколько горит, жар, пепел | `Burn(ref m, воспламенение, пламя, тепло, секунды, доля пепла)`; общие `WoodFlame`, `CoalFlame`. Физика — `BurnK` (`sim`) |
| Сколько ударов, что высыпается | `Mine(id, hits, loose, sound)`; сколько штук — поле `yield` |
| Новый сыпучий ресурс | id в `Mat`, строка таблицы, затем `MachineSystem.StorageItems` (склад), `ValveSystem.Loose` (фильтр), `App.Palette` (кисть) |
| Руда → расплав → застывший металл → слиток | `hotT/hotTo`, `coldT/coldTo/coldLatent`; слитки — в конце `Build` |
| Реакции жидкостей (сплавы, лава + вода) | `MaterialDB.BuildReactions` |
| На какой глубине какая руда, размер жил, доля богатых | `Assets/StreamingAssets/world.json` — без сборки, F5 |
| Новый ресурс в земле | материал в `Materials.cs`, строка в `ores` файла `world.json` (`material` — имя из `Mat`) |
| Пещеры, холмы, слои породы | `WorldGen`: `Column` (порода и пещеры), `Hills` (рельеф) |
| Испарение, лужи высыхают, озёра статичны | числа — `evaporation` в `world.json` → `FluidSim.SetEvaporation`; формула — `Drying` (`sim`, зовёт `HeatApply`), `evaporate` в `MatProps` |
| Температура по глубине, холод под землёй | `ground` в `world.json` → `FluidSim.CoolDown`; `RestAt`/`RestT`, ядро `RestGrid` (`sim`) |
| Сетка на фоне при стройке лент | `BuildUI.WantsGrid`, `FluidRenderer.LineGrid`, `GridOver` (`ren`) |
| Хоткеи 1–0 в разделе | `BuildUI.PickSlot`, `DrawSlotKey`; материал — `PickMaterialSlot` (Shift) |
| Разворот наклонных лент | `TurnAt` (`BuildLine.cs`), зовёт `RunTo` |
| Высота туч | `Weather.CloudBase` |

## Стройка и экономика
| Что | Где |
|---|---|
| Цена, скорость, набор материалов постройки, текст подсказки | `BC.BuildCategories`: `Price(материал, штук, скорость, сырьё)` |
| Новая форма платформы | `Shape(...)` там же, одна строка |
| Оплата со складов, стройплощадка «3/5», доставка крюком | `ConstructionSystem` (`Construction.cs`): `Start`, `Pull`, `Deliver` |
| Цена по кубам, остаток от деления на 4 | `MS.BookCubes`, `UnbookCubes`, `RefundCubes`, `spare` |
| Замена постройки из другого материала | `BuildUI`: `ReplaceTarget`, `GetQuote`, `Replaceable*`; сохранение состояния — `Rebuild` в системе механизма |
| Возврат сырья при разборе | `MS.Refund`, `RefundCubes` |
| Что берёт масс-драйвер, лимит в минуту, цена | `Market.Demands` (`Construction.cs`), одна строка на товар |
| Новая веха | строка в `Market.Milestones` |
| Новое улучшение | строка `Add` в `Upgrades`, действие — `Level`/`Owned` там, где нужно |
| Закрыть здание до покупки | узел в `Upgrades` + строка в `Upgrades.For` |
| Значок материала | `ToolIcons.Item(mat)`: форма по группе, цвет из таблицы |
| Карточка «Инфо» для нового здания | ветка в `InfoOverlay.Describe` |
| Монеты | `Market` (`Coins`, `Spend`), счётчик рисует `BuildUI`, приход — `MS.StepShots` |
| Список запасов справа | `BuildUI.DrawStock` |

## Механизмы
| Что | Где |
|---|---|
| Лесопилка (бывший верстак) и её рецепты | рецепт = строка в `Recipes.Sawmill` (`MS`); крафт — `MS.Craft`; рисунок — `DrawSawmill` (пилы — `SawAt`); панель — `BenchPanel` |
| Питомник: сколько веток, время | `Recipes.Nursery` (`MS`); горшки — `DrawBench` |
| Лесник: шаги, скорость, груз за рейс | `Planter.cs`: `StepPlanter` (состояния), `ClawSpeed`, `ClawLoad`, `SaplingRoom`, `MaxDrop`; проверка места — `GroundUnder`; панель — `PlanterPanel` |
| Рост дерева: время, стадии, вид | `Trees.cs`: `StageSeconds`, `Stages`, `Sizes`, `Shape`; без сборки — `-growth <с>` |
| Литейная машина | `Recipes.Caster`; приём расплава — `MS.TakeMelt` + ядро `SinkK`, чаша — `MS.Cup`; температура слитков — `HotShare`; рисунок — `DrawCaster` |
| Склад: вместимость, порты, фильтры | `MS.StorageCapacity`, `StoragePorts`, `StoragePanel`, `DrawStorage` |
| Магазин | `MS.DrawShop`, `ShopPanel`, спрос — `Market` |
| Как груз входит с ленты и выходит на ленту | `MS.Tick` → ядро `PortK` → `MS.OnPorts` |
| Форма тела механизма, зеркало (R) | `MS.Body`, `LayoutPorts` |
| Механизм сгорел или разрушен: пропадает вывеска, высыпается содержимое | `MS.CheckBodies` (порог `Broken`) → `Destroy` → `Empty`; у бура — `DrillSystem.CheckBodies` |
| Бур | `DrillSystem.cs`: рейс — `Step`, в чашу — `Dump`, размеры — `BowlW`/`BowlH`, выходы — `PortCube`/`Foot`, панель — `App.DrawDrillPanel` |
| Турбина, колесо | `WheelSystem.cs`; удары частиц — `CollideWheel`, тепло — `WheelHeatK` (`sim`) |

## Логистика
| Что | Где |
|---|---|
| Лента: скорость | `beltSpeed` материала; общий шаг — `FluidSim.ConveyorEvery`. Новая лента = материал в `belts` (`BC`) |
| Как едет груз, подъём по ступеням | `ConveyorK` (`sim`); вид — `ShadeSolid`, ветка `CELL_CONVEYOR` (`ren`) |
| Клапан, фильтр | `ValveSystem.cs`, маски `ValveMask`; проход частиц — `Integrate`, кубов — `PowderK`/`ConveyorK` |
| Разделитель: деление, фильтр, скорость | `Splitter.cs`: `SplitterTake` (куда), `SplitterIntake` (что брать), `StepSplitter` (скорость = `beltSpeed`), панель — `SplitterPanel` |
| Жёлоб | `Item.trough` (`BC`), флаг `CELL_TROUGH`. В физике это только дно; передняя стенка (`TROUGH_H`) нарисована: `TroughWall`, `ShadeTrough`, прозрачность под курсором — `HoverPos` (`ren`) |
| Жёлоб, лента и клапан не остужают расплав и не проводят жар | `LINING` (`SimCommon.hlsl`), действует в `HeatInit` для негорючих материалов |

## Инструменты игрока
| Что | Где |
|---|---|
| Наклонная лента/жёлоб рисуется ровной полосой под 45° | `SlopeOf`, `SlopeAcross`, `SlopeCut` (`FluidRender.compute`) |
| Сбор: удары, трещины, обрушение дерева | `PlayerTools`: `Hit`, `OnHit`, `Fell` |
| Захват | `GrabStart/Step/End/Release`, ядра `GrabK`/`DropK` |
| Нагрев | `Ignite`; потолок — `FluidSim.IgniteCap` |
| Разбор | `Dismantle` |
| Иконка | `ToolIcons.cs` (проверка — `-showicons`) |
| Звук | `GameAudio.cs` (синтез в коде) |

## Мир, физика, картинка
| Что | Где |
|---|---|
| Видимость в грунте: 10 кубов ясно, ещё 10 с затемнением | `FluidSim.SightClear`, `SightEnd`; расчёт — `RevealK` (`sim`); затемнение — `SightAt`, `Hidden`, `HiddenGround` (`ren`). Сбор невидимого запрещён через `ReadSeen` |
| Тепло, теплопроводность, остывание | `HeatInit/HeatDiffuse/HeatFinish`, частицы — `HeatApply` (`sim`) |
| Плавление кубов / застывание частиц | `MeltCells` / `HeatApply` |
| Сколько жара огня идёт в воздух, сколько вверх | `FlameAir`, `FLAME_REACH` в `BurnK` |
| Ветер, конвекция, пар | `Air*K`, частицы — `windDrag` |
| Свет, небо, вода, лава, пламя | `ren`: `LightStep`, `SkyColor`, `FinalPass`, `Flames` |
| Режимы T (тепло) и Y (воздух) | `ViewMode` в `FinalPass` |
| Камера, клавиши | `App.HandleInput` |
| Частота кадров | `App.PaceFrames` |

## Чего пока нет (не искать)
Электрика, трубы — пустые разделы меню. Поворот и сохранение чертежей на диск, склад из камня, сохранение игры, подогреваемые желоба — не сделаны.
