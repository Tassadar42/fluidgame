# Карта фич: что имеет в виду автор → где править

Читать **первым**, если просьба сформулирована словами игры («масс-драйвер», «жёлоб», «туман»), а не именами файлов. Найди строку, открой только названные места (`grep` по имени метода, файлы целиком не нужны). Поведение глазами игрока и числа — в [README](../README.md), устройство движка — в [ARCHITECTURE](ARCHITECTURE.md), как не испортить скорость и физику — в [KNOWHOW](KNOWHOW.md).

Сокращения: `MS` = `MachineSystem.cs`, `BC` = `BuildCatalog.cs`, `App` = `SandboxApp.cs`, `sim` = `FluidSim.compute`, `ren` = `FluidRender.compute`.

## Словарь автора
| Говорит | Имеет в виду |
|---|---|
| кубик, маленький блок | куб сетки = 2×2 единицы (`FluidSim.Cube`) |
| строительный блок, блок, квадрат | форма 4×4 куба (`BuildCatalog.N`); сетки у стройки нет, позиции — в кубах |
| прилипание | `BuildUI.Snap` (C): `FindAnchor`/`SnapEnd` для линий, `SnapPos` для форм и механизмов (`BuildLine.cs`): механизм сдвигается только к порту, ленте или соседу |
| вплотную, впритык, без ленты, «бур не отдаёт в разделитель» | `Docking.cs`: `FindDocks` (кто с кем), `HandOver` (из машины в машину), `Reach` + `PortK` `\|128` (из чаши); как встаёт призрак — `Docks`, `SnapTurned` (`BuildLine.cs`); `-docktest` |
| вести стену прямо, мышь косит | `BuildUI.PaintShape`: ось — `AxisOf`, закрепляется после `LockAfter` блоков; Shift — свободно |
| подсветка входов и выходов (выбрана лента или платформа) | `BuildUI.DrawTargets`/`DrawTarget`; места — `MS.Feet`, `MS.Cup`, `ValveSystem.Outlet` |
| вести ленту, путь ленты, по точкам, узлы, «сам найдёт дорогу» | `BeltRoute.cs`: `PlanBelt` (каждый кадр), `RouteNodeAt` (к чему прилипла точка), `ClickRoute`, `ConfirmRoute`, `DropRoute` (Esc); поиск — `BeltSearch` (`BeltPath.cs`), цены поворотов там же |
| протянуть балку, линия | `Run` + `BuildUI.RunTo` (по мыши) → `PlaceRun` (заказ), `BuildLine.cs`; ленты игрок так больше не ведёт, но тесты кладут |
| пневмотруба, труба для груза | `Tubes.cs`: `TubeSystem` (`Speeds`, `ItemWatts`, `CubesPerIngot`, `MouthPrice`), постройка — `Tubing.cs`; входы и выходы — машины `TubeIn`, `TubeOut` |
| земля, участок, купить землю | `Land.cs`: `HomeW`, `PlotW`, `PriceOf`, `ForSale` (только соседний), `DrawQuestion` (окно), `DrawWorld` (затенение); запрет стройки — `BuildUI.OnForeign`; продавать по глубине — менять `PlotAt` |
| озеро у старта | `WorldGen.DigHome`; проверка — `own=` в `-seedtest` |
| ленты пересекаются, наезжают | `BuildUI.Plan` (`Judge`, `InLane`): наклонная цела, горизонтальная уступает; подъём груза — `BELT_CLIMB` в `ConveyorK` |
| радиус сбора, пятно добычи | `MineShape` (`Upgrades.cs`): кольца `Rings`, уровень → клетки |
| пушка доставки, пушка, магазин, орбитальная пушка, масс-драйвер (старое имя) | `MachineKind.Launcher`, `Launcher.cs`; спрос и таймер — `Market` (`Construction.cs`) |
| путь снаряда, траектория пушки | `MS.Lane`; проверки и подсветка при стройке — `ShotLanes.cs` |
| улучшения, сетка, паутина, науки | `Upgrades.cs`: узлы — строки `Add` в конструкторе `Upgrades`, экран — `UpgradeScreen` |
| вехи, прогресс-бар трат | `Market.Milestones`, рисует `UpgradeScreen.DrawTop` |
| режим Tab, инфо, значки над постройками | `InfoOverlay.cs`: `Describe` — что показать, `Card` — чем |
| карточка блока, поп-ап под курсором, что за блок | `BlockTip.cs`: `Describe` и `Action` — что написано, `Update` — когда видна, `Place` — где стоит; данные — ядро `Probe` (`sim`) |
| чертёж | `Blueprint`, `Blueprints.cs`: `Capture`, `PrintBlocked`, `PlacePrint`; наибольшая рамка — `MaxPrintSide` |
| скопировать, Ctrl+C, «Копия» | `StartCopy`, `EndPrint`, `Copying` (`Blueprints.cs`): тот же чертёж, но без места и сразу на курсор; кнопка — `Hud.Tools` |
| бревно, доска, щебень, слиток, зола (пепел) | сыпучий куб-порошок (`Solid\|Powder`): падает, едет по ленте, лежит на складе. 1 куб = 1 штука |
| дерево, камень (о постройке) | твёрдый материал; платят за него сыпучим `MaterialDB.ItemOf`: дерево — брёвнами, камень — щебнем, железо, медь, сталь — слитками |
| захват, крюк, подобрать | `PlayerTools.Tool.Grab` (G); радиус — `GrabRadius`; вместимость — `Upgrades.HandCapacity`; жидкости — `GrabFluidK`/`DropFluidK`; отпускание — `PlayerTools.Release`, `LetGo` |
| груз застрял на крюке, выгружается сам | `PlayerTools.Linger` (задержка `LingerRest`, повтор `LingerRetry`) |
| сбор, долбёжка, копать, кирка/топор | `Tool.Mine` (Q): удары по **природному** и по застывшему расплаву; что во что рассыпается — `Mine(...)` в конце `MaterialDB.Build` |
| разбор, снести | `Tool.Deconstruct` (X): только **построенное**, с возвратом цены; размер кисти — `DeconSide`, `DeconMost`, `Resize` (Ctrl+колесо) |
| улучшить ленту, заменить материал ленты | `BeltSwap.cs`: вся лента от начала до конца или кусок между двумя кликами; `-pointtest` |
| строить по точкам, «на ПКМ закончить» | ленты — `BeltRoute.cs`, трубы — `Piping.cs`, пневмотрубы — `Tubing.cs`, провода — `Wiring.cs`, сигнальные — `Signaling.cs`; общее — `BuildUI.Routing`, `ConfirmRoute`, `UnpointRoute`, `DropRoute`; новая постройка линией обязана отвечать на них |
| нагрев, поджечь | `Tool.Ignite` (E); что зажигает уровень — `Upgrades.HeatCaps`, `HeatClicks`; цены — узел `heat` (`costs`) |
| ремонт, починить, молоток | `Tool.Repair` (B), `Repair.cs`: `FindDamaged` (что и почём), `DrawDamaged` (рамки); кубы возвращает `Mend` в `MS`, `DrillSystem`, `ValveSystem`; узел `repair` |
| георадар, разведка, стрелки к залежам | `Tool.Radar` (N), `OreRadar.cs`: что ищет и в каком порядке открывается — `Ores`, перезарядка — `RadarRest`, сколько видны линии — `Keeps`, длина стрелки, её яркая часть и прозрачность на конце — `RayFull`, `RaySolid`, `RayEnd`, где останавливается — `Search`; цены — `RadarCosts` (`Upgrades.cs`); `-radartest` |
| прежний георадар, «просветить столб земли» | `Radar.cs`, `RadarTest.cs` под `#if OLD_RADAR`: код цел, но не собирается; столбы открывает `Scans` в `SightK` |
| захват горячего | узел `hot`, `Upgrades.HotLiquids`, порог 100 °C — `PlayerTools.HotFrom`, на видеокарте — `GrabHot`; `-lavatest` |
| зажать кнопку, скорость ударов, перезарядка | `PlayerTools.HitInterval`, `IgniteInterval` — игровые секунды; `Strike`, `Cool`, часы `clock` |
| уведомления, журнал, лог, «внизу справа» | `Alerts.Tell` (случилось) и `Alerts.Trouble` (длится) — `Alerts.cs`; важность, звук, сколько видно — таблица `Rules`; вид и клики — `AlertPanel.cs`; иконка — `ToolIcons.Alert` |
| тревога, пожар, мигает красным, сброс скорости | `Watch.cs`; что горит — `sim.Burning` из `StatsCells` (`ZoneAdd`), звук — `Sfx.Alarm` |
| затопило ленту, вода мешает | `Watch.cs`, `sim.Afloat`; условие — `AfloatOverBelt` (`sim`) |
| склад заполнился | `MS.Brim` (одна строка, снова — после разгрузки на `RoomAgain`), `Alerts.Kind.Storage`; `-alerttest`, `full=` |
| слишком темно, копать в темноте | `PlayerTools.TooDark`, `Dark`, порог — `FluidSim.SeenLeast` |
| склад кубиками, взять из склада крюком | `StorageView.cs` (раскладка — она же для крюка и карточки), `PlayerTools.FromStorage`, `MS.GoodsAt`, `TakeOut`; рисунок кубика — `BlockArt.cs` |
| огонь внутри кучи, нижнее бревно горит | `AirDepth` в `BurnK` (`sim`), крутизна — `DeepSlow` (`FluidSim.cs`); `-heaptest` |
| эффективность 50 %/75 % | `Option.speed` постройки в `BC`; у лент — `beltSpeed` материала |
| бойлер, котёл, паровой двигатель | стартовая сцена `ScenePresets.SteamEngine` |
| плавильня | **не здание**: постройка игрока из камня, клапанов, лент и желобов, плавит физикой. Пример — `App.SmeltTest` |
| литейная машина, выплавка/формовка слитков | `MachineKind.Caster`; что лить — `ChooseMelt`, что берёт чаша — `CastMask`, `CupRoom`, `AddMelt`; рисунок — `DrawCaster`, панель — `CasterPanel` (`MachineSystem.cs`) |
| стекло, стекольная смесь, чистый песок, стеклянные слитки | песок → `CleanSand` → с золой `GlassMix` (`Recipes.Mixer`) → `Mat.MoltenGlass`, `GlassIngot`, `Glass` (`Materials.cs`); плавится при `GlassMelts`, застывает при `GlassSets`; отливка — `Recipes.Caster`; вид — `MAT_GLASS` в `BlockPaint` (`ren`) |
| дробилка, шредер, измельчитель | `MachineKind.Crusher` (`Crusher.cs`) |
| смеситель, промывка, очищающая машина, мойка, разбавить глину | `MachineKind.Mixer`, `Mixer.cs`; что во что — `Recipes.Mixer` (`MachineSystem.cs`); вода и жидкий продукт — `wetIn`, `wetOut`; с током — `MixerBoost`; `-mixtest mix` |
| кирпич, глина, сырец, сушка, обжиг | сушка — `dryTo…`, `crackTo` в `Materials.cs` (`ClayFrom`, `ClayUpTo`, `ClaySeconds`, `ClayCold`) и `DryOut` (`sim`); обжиг — `charT…` (`FireFrom`, `FireSeconds`) и `Smoulder` (`sim`); `-mixtest dry`, `fire` |
| бетон, застывает, под водой | `Mat.WetConcrete` → `Mat.Concrete`, `ConcreteSeconds`, `DryOut` (`sim`); `-mixtest concrete` |
| теплоизоляция кирпича, стена держит тепло | строка `BrickWall` в `Materials.cs`: `conductivity`, `heatCap`; `-mixtest walls` |
| клапан выпускает горячий воздух, утечка | `PowderK` (`sim`), ветка `valve`; `-mixtest leak` |
| лесник, машина для деревьев, крюк лесника, ряд лесников | `MachineKind.Forester` (`Forester.cs`), дерево — `TreeGrowth` (`Trees.cs`), ряд — `FindRows` |
| старый лесник, вышка | `MachineKind.Planter` (`Planter.cs`): скрыт (`hidden` в `BC`), в старых сохранениях работает; вернуть — убрать `hidden` |
| скорость роста деревьев | `Upgrades.Growth` (узел `growth`), ступень — `GrowthStep`, цены — `GrowthCosts`; умножается на скорость самого лесника (стеклянный — 200 %, `Price2(…, 2f)` в `BC`): `TreePace` в `Forester.cs` |
| питомник, саженцы | `MachineKind.Nursery`, `Mat.Sapling`, корпус 4×2 и порты `SawPorts`, отрисовка `DrawNursery` |
| электричество, ток, провод, опора, аккумулятор, генератор, динамо, магнит, ватты | `PowerSystem.cs`: сколько даёт динамо — `CouldMake`, предел оборотов — `Rated`; расчёт тока, напряжения и потерь — `PowerGrid.cs`, `Run` и `Solve`; длина провода — `WireReach`; постройка — `Wiring.cs`; задний слой — `BackLineK` (`ren`) |
| дозатор, накладка на ленту, «штук в секунду» | `DoserSystem` (`Doser.cs`): `rate`, полная скорость ленты — `Full`, наименьшее — `Least`; считает ядро `DoseK`, куб снимает с нормы `ConveyorK` (`DoseLeft`); цена — `BuildCatalog`; `-dosetest` |
| сталь, уголь в тигле, науглероживание | `Dissolve(…)` в `MaterialDB.BuildReactions`, само превращение — `HeatApply` |
| золото | строка `GoldVein` в `world.json`, свойства — `Materials.cs` |
| разделитель, развилка, I и II | `MachineKind.Splitter` (`Splitter.cs`), I — нижний выход, II — верхний |
| запрыгивает на верхнюю ленту из очереди, перескакивает на соседнюю | `BeltOverhead` в `ConveyorK`; `-jumptest`, `over`/`stairs`/`turn` |
| прыгает туда-сюда, откат, отскок с ленты | предсказание в `PowderK`/`ConveyorK` (`Landing`, `BeltUnder`), у машин — `Port.room` в `MS.Tick`/`OnPorts`; `-jumptest` |
| выход без ленты, сыплет вниз | режимы `PortK` `\|8`, `\|32`, `\|64`; подписи — `OutletText` (`Splitter.cs`) |
| перекрёсток, крест-накрест | `MachineKind.Crossing` (`Crossing.cs`): варианты R — `CrossPorts`, `Machine.turn` |
| поставить поверх ленты, заменить блоки | `BuildUI.GoesOver`/`Replaceable`/`ClearUnder`; клапан вровень с лентой — `LevelBelt`, `Valve.belt` |
| отмена, Ctrl+Z | `Undo.cs`: `Deed` — последнее действие, `Undo`, `PutBack` |
| стрелка на клапане | `ValveCubes` и стрелка с боковыми полосами для фильтра в `ShadeSolid` (`ren`), направление — `ValveDir` |
| груз высыпался за стену, крюк в узком месте | `Reach.Find` — свободные связные кубы, `FluidSim.DropInto` кладёт по маске |
| дырка в начале жёлоба или ленты | `BuildUI.Grip` (откуда начинается линия), `branch` в `Plan` |
| чаша, буфер бура или старого лесника | настоящие кубы в мире: `DrillSystem.Bowl`, `MS.PlanterBowl`; кладёт `FluidSim.DropIn`, на ленту берёт `PortK` (`\|16`), сосед вплотную — (`\|128`) |
| расплав, плавленая медь | частицы `Mat.Molten*` |
| тонет, всплывает, плавает, плотность | сыпучее — `PowderFree`/`PowderRises`/`Lift` (`PowderK`), жидкости — `LayerLift`, `LayerStir` (`CalcForces`); сама плотность — `mass` в `Materials.cs`; `-densitytest` |
| давление, напор, струя из дыры, столб воды | само выходит из SPH (`PressureOf`, `CalcForces`); предел — `HeadLimit` (`FluidSim.cs`, кубов высоты) → `JetSpeed`; напор в трубах — отдельно, `Hydraulics.cs`; `-flowtest` |
| вязкость, густота, «тяжело расцепляется», мазут, нефть, расплавы | `viscosity` в `Materials.cs`, у всех расплавов общая — `MeltViscosity`; скорость за клапаном — `ValveRun` (`Integrate`); прилипание к полу — `WallGrip` (`Integrate`); в смеси с чужой жидкостью слабеет — `wOther` (`CalcForces`) |
| плескучесть, брызги, инертность тяжёлого | `Heft`, `HeftFrom` (`CalcForces`): у быстрого потока трение растёт со скоростью и с `mass` сверх 1 |
| струя из клапана, вес расплава | пропуск — `ValveRoom` (`Integrate`); вес — `gravity` (`MeltGravity`) в `Materials.cs` |
| загорается издалека, теплоизоляция | воздух — `AirCond`, `AirAmbient` (`FluidSim.cs`); стены — `conductivity` (камень 1,3, базальт 0,3); `-heattest` |
| вместимость склада, каменный и металлические склады | `MachineSystem.CapacityOf`, из чего бывают — `StorageMats`; цены — строка `Storage` в `BuildCatalog`; «не поместится» — `BuildUI` |
| олово, бронза | убраны 2026-12-30. Из старых сохранений приходят другим материалом: `SaveFile.Gone` (бронза → медь, олово → камень). Сплавлять расплавы движок умеет: `Alloy` в `MaterialDB.BuildReactions` |
| железо | `Mat.Metal` (id старый), расплав `Mat.MoltenMetal`; слова «металл» в интерфейсе нет |
| жёлоб (скрыт из меню) | `hidden = true` у двух строк в `BuildCatalog`; убрать — вернутся |
| засор, пробка в жёлобе | расплав, застывший в `Mat.Copper` и т.п.; выбивается «Сбором» |
| жила, пласт, вкрапление руды | `WorldGen.Place`/`Grow`; глубины, размеры, частота — `world.json` (`WorldConfig`) |
| богатая жила, истинная, сверкающая | флаг `CELL_RICH` на кубах обычной руды; плавление — заглушка `RICH_MELT`/`RichMeltT` (99999), в карточке вместо числа «нельзя расплавить»; остаток — `DrillSystem.RichLeft`; блёстки — `ShadeSolid` (`ren`) |
| земля твёрдая, рыхлая, сыпучая, осыпается, лопата | в мире — `Mat.Dirt` (твёрдая, `WorldGen.Column`), раскопанная — `Mat.LooseDirt` (порошок); удары и во что рассыпается — `Mine` в `Materials.cs`; вид — `BlockPaint`, `ShadeSolid` (`ren`); `-earthtest` |
| лава под землёй, озёра лавы | `lava` в `world.json`, `WorldGen.Magma`, `LavaList`; почему не стынет — `FluidSim.HotGround`; `-lavatest` |
| случайный мир, сид, зерно | `seed` в `world.json` (0 — случайный), `ScenePresets.Seed`, `-seed <n>`; тесты всегда берут `TestSeed` = 1234; `-seedtest <n>` |
| дождь, туча, стена дождя | `Weather.cs` (когда, где, сколько), первый — `rain.firstMinutes` в `world.json`, `RainK` (`sim`, капли), `RainOver`/`SkyColor` (`ren`, вид) |
| песок под землёй, карман песка | `pockets` в `world.json`, `WorldGen.Fill` |
| песок на дне, пляж | `lakes.sand` в `world.json`, `WorldGen.SandAt`/`Bed` |
| озеро, пруд | `WorldGen.Dig` (чаша в низине), вода — `ScenePresets.FillLakes` |
| родник, источник на дне озера | `Mat.Spring`, `Springs.cs`; числа — `springs` в `world.json`; медленное испарение вокруг — `SpringAura` в `Drying` (`sim`); вид — `MAT_SPRING` в `ren`; `-springtest` |
| известняк, сланец, кварцит, обсидиан, твёрдая порода | строки `Rock(...)` в `MaterialDB.Build`; глубины — `strata` в `world.json`; вид — `DeepRock` (`ren`) |
| конфиг мира | `Assets/StreamingAssets/world.json`, перечитывается по «Новый мир» |
| туман войны, обзор, глубина, темно в пещере | запас хода света, `SightK` (`sim`): цены куба, `DAY_REACH`, `SeenBy` — `SimCommon.hlsl`; что держит свет — `Ground`: только порода на своём месте, сверяется с `OriginMatR` |
| пар проходит сквозь стену | частицы — `PushTo` (`sim`), картинка — `GasOpen`, `Reaches` (`ren`); `-leaktest`, для сохранения `-load <файл> -steammap` |
| тревога, что плавятся постройки | `Watch.cs` (`LookForMelt`, `ReportMelt`), событие из ядра — `ZoneAdd(q, 3)` в `MeltCells`, трубы, провода, скважины — `Alerts.Melts`; `-alarmtest melt` |
| лампа, фонарь, свет в пещере | `LampSystem.cs` (`Fuels`: топливо, время, дальность), `LampK`, `LampHeatK` (`sim`), цвет — `LampLight`, `LightPrep` (`ren`) |
| тени, тень слишком тёмная | `LightAt` + `ShadowFloor` (`ren`), растекание — `LightStep`, свет неба на весь мир — `SunOf` (`SightK`) |
| отладочная панель, панель слева | `App.DrawDebugPanel` (Z, `-debug`); новое для игрока туда **не** добавлять |
| нижняя панель, меню стройки, материалы справа | `BuildUI.Draw`, раскладка — `BuildUI.Layout` |
| столбик инструментов, кнопки видов, пауза и скорость, шкала тепла | `Hud` (`Hud.cs`): раскладка — `Hud.Layout`, что за кнопки — `App.FillHud` |
| меню, настройки, список клавиш | `GameMenu.cs`, сами настройки — `GameSettings.cs` |
| ролик, видео в подсказке, гифка, «пересними ролики» | `Clips.cs`; переснять — `Tools/make_clips.ps1`, как добавить — `docs/CLIPS.md` |
| обучение, подсказки, туториал, первые шаги, стрелка | `Guide.cs`: шаги — `MakeChains`, рамка на кнопке — `Marked` (метки `tool:`, `cat:`, `item:`, `btn:`, `up:`); какая цепочка после какой — `Chain.after` |
| старт игры, начало, новый мир, деревья у площадки | `ScenePresets.Landscape`, `WorldGen` (`homeTrees`), камера — `App.FitCamera` |
| сохранение, загрузка, F5/F9, автосохранение | `SaveSystem.cs`; что пишет система — `SaveParts.cs`; формат — `SaveFile.cs`; снимок кубов и частиц — `FluidSimSave.cs`, `SnapTilesK`/`SnapPartsK` (`sim`); страницы меню — `GameMenu.cs` |
| размер интерфейса | `Ui` (`Hud.cs`): `Ui.W/H`, `Ui.ToUi`, между `Ui.Begin` и `Ui.End` |
| скорость ×1–×3, пауза, часы мира, «на паузе всё замирает» | `GameClock.cs` (`Now`, `Look`, `Real`), такт — `App.Tick`; проверка — `-pauseat` |
| описание справа, карточка материала | `BuildUI.MaterialInfo` |

| заслонка, выезжающий блок, балка на движке | `MachineKind.Gate`, `Gate.cs`; ход — `RunGates` → ядро `GateK`, мышью — `Drag` |
| привод, поршень, «как в Майнкрафте», стержень вверх-вниз | `MachineKind.Drive`, `Drive.cs`; ход — `RunDrives` → ядро `DriveK`, мышью — `StartDrag` и `Slides` в `Gate.cs`; `-drivetest` |
| реактор, цепная реакция, нейтроны, «нейтрино» | `NeutronK` и `FissionK` (`sim`); числа — `FissionSlow`, `FissionHot`, `FissionHeat`, `FissionLife` (`FluidSim.cs`) и поля урана и графита в `Materials.cs`; карточка — `BlockTip.Reaction`; `-reactortest` |
| карта нейтронов, карта реакции (J) | `ViewMode == 3` в `ren`, шкала — `Hud.DrawNeutronLegend` |
| обогатитель, очистка урана | `MachineKind.Enricher`, `Enricher.cs`; рецепты (руда и промытая `CleanOre`) — `Recipes.Enricher`, какой — `ChooseOre`; куда что выходит — `SortedLets` (`Mixer.cs`) |
| отработанное топливо, другой уран | `Mat.SpentFuel`, `spentTo` у урана; как скоро — `FissionLife` |
| материалы турбины, чем медная лучше деревянной | `WheelSystem.Makes`: вес, сила потока, измеренный ток, слова для карточки; `-bigtest makes` |
| карточка материала при стройке, что в ней написано | `BuildUI.MaterialInfo`, `Means` — свои строки у каждого вида построек |
| большая турбина, много лопастей, изометрия | `Wheel.rows`, `BuildCatalog.Kind.BigTurbine`; вид задних рядов — `RearRows` (`ren`). **Убрана из игры на время**, в старых сохранениях работает; вернуть — снять `//` с двух строк `bigTurbine` в `Upgrades.cs` и убрать `hidden` у неё в `BC` |
| датчик, сигнал, логика, автоматика, редстоун, «как в Factorio» | `SignalSystem` (`Signals.cs`), панели — `SignalArt.cs`, постройка — `Signaling.cs` |
| гистерезис, «чтобы не щёлкал» | `Setup.gap`, «Запас до выключения» |
| тревога, сирена, свой алерт | прибор `DeviceKind.Siren` → `Alerts.Trouble` |
| зеркала, солнце, солнечные панели | `MachineKind.Mirrors`, `Mirrors.cs` → ядро `SunK`; мощность — `MirrorHeat`; почему под крышей вода успевает закипеть — `sky` в `Drying` (`sim`); `-suntest`, `-suntest boil` |
| охладитель, кондиционер, холодильник, тепловой насос | `MachineKind.Cooler` / `CoolerSide`, `Cooler.cs` → ядро `CoolK` |
| излучатель, фотоэлемент, термофотоэлемент, ток из света, инфракрасное излучение | `MachineKind.Emitter…`, `Photo…`, `Photo.cs` → ядро `ShineK`; материал раннего — `Mat.Carbide`; `-phototest`, `-boiltest light` |
| древесный уголь, угли, углевыжигательная печь, обугливание | `MatProps.charT…`, `Char(…)` в `Materials.cs`, `Smoulder` в `BurnK` |
| большой бур | `Kind.BigDrill`, `DrillSystem.BigW`; это тот же `Drill`, только шире |

## Ресурсы и материалы
| Что | Где |
|---|---|
| Любое свойство материала (плавление, горение, плотность, цвет) | строка в `MaterialDB.Build` (`Materials.cs`) |
| Температура горения, сколько горит, жар, зола (пепел) | `Burn(ref m, воспламенение, пламя, тепло, секунды, доля золы)`; общие `WoodFlame`, `CoalFlame`. Физика — `BurnK` (`sim`) |
| Обугливание без воздуха: с какой температуры, как быстро, сколько угля | `CharFrom`, `CharGain`, `Char(ref m, секунды)` (`Materials.cs`); само правило — `Smoulder` в `BurnK` (`sim`); проверка — `-chartest` и `-columntest` вместе |
| Сколько ударов, что высыпается | `Mine(id, hits, loose, sound)`; сколько штук — поле `yield` |
| Новый сыпучий ресурс | id в `Mat`, строка таблицы, затем `MachineSystem.StorageItems` (склад), `ValveSystem.Loose` (фильтр), `App.Palette` (кисть) |
| Руда → расплав → застывший металл → слиток | `hotT/hotTo`, `coldT/coldTo/coldLatent`; когда расплав ложится твёрдым — `SetSpeed`, `SetCold` (`HeatApply`); слитки — в конце `Build` |
| Реакции жидкостей (сплавы, лава + вода) | `MaterialDB.BuildReactions` |
| На какой глубине какая руда, размер жил, доля богатых и во сколько раз они меньше (`rich.size`), у каких руд богатых нет (`rich.except`, сейчас уголь) | `Assets/StreamingAssets/world.json` — без сборки, «Новый мир» |
| Новый ресурс в земле | материал в `Materials.cs`, строка в `ores` файла `world.json` (`material` — имя из `Mat`) |
| Пещеры, холмы, слои породы | `WorldGen`: `Column` (порода и пещеры), `StratumTop` (границы пластов), `Sealed` (верх пласта почти без пещер: `caves` в `world.json`), `Hills` (рельеф) |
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
| Чем платят за куб и что возвращается (дерево — брёвна, деревянная лента — доски) | `BC.PaidWith(mat, flags)` |
| Новая форма платформы | `Shape(...)` там же, одна строка |
| Оплата со складов, стройплощадка «3/5», доставка крюком | `ConstructionSystem` (`Construction.cs`): `Start`, `Pull`, `Deliver` |
| Жидкость в цене постройки: бетон крюком или трубой | второй материал `Price2` — жидкость; `Site.Wet`, `Tap`, `Pour`, конец трубы у стройки и заглушка у готовой машины — `PipeSystem.Rebuild`; щебень вместо застывшего — `MS.SetOf` |
| Цена по кубам, остаток от деления на 4 | `MS.BookCubes`, `UnbookCubes`, `RefundCubes`, `spare` |
| Какой материал выбран в меню стройки (по умолчанию брёвна) | `BuildUI`: `Select`, `PickMaterial`, `picked`, `lastMaterial`; новый мир — `Forget`, сохранение — кусок `build` в `SaveParts.cs` |
| Замена постройки из другого материала | `BuildUI`: `ReplaceTarget`, `GetQuote`, `Replaceable*`; сохранение состояния — `Rebuild` в системе механизма |
| Возврат сырья при разборе | `MS.Refund`, `RefundCubes` |
| Кнопка «Всё горючее» в фильтрах | `ValveSystem.FuelButton`, что считается топливом — `MaterialDB.Fuels` |
| Что берёт пушка доставки, лимит в минуту, цена | `Market.Demands` (`Construction.cs`), одна строка на товар |
| Новая веха | строка в `Market.Milestones` |
| Новое улучшение | строка `Add` в `Upgrades`, действие — свойство рядом с `PumpLift` и `Upgrades.Now` там, где нужно; замок на постройку или на её материал — `Upgrades.For` |
| Товары пушки доставки, цены, вехи | `Market.Demands`, `Market.Milestones` (`Construction.cs`) |
| Темп игры (расчёт по скоростям из автотестов, не прохождение): всё для нефти стоит 6825 монет из 88 255 за всю сетку; доски дают до 60–240 монет/мин, печь меди ≈ 50, стали ≈ 70; бур ≈ 10–12 мин. Дальше (медь ≈ 20, сталь ≈ 45, нефть ≈ 75–90) считалось до подорожания и медленного деревянного бура, теперь дольше: пересчитать | цены — `Upgrades`, спрос — `Market` |
| Закрыть здание до покупки | узел в `Upgrades` + строка в `Upgrades.For` |
| Стройка из меди / железа / стали, медный бур, стальной бур | узлы `copper`, `iron`, `steel`; `Upgrades.For(постройка, материал)`: первый материал в списке открывает само здание, остальные — наука материала. Новый вариант постройки — `Option` в `BuildCatalog`, замок появится сам |
| Ускорение от тока, сколько Вт берёт бур или лесопилка | `BuildCatalog`: `SmallWatts`, `DrillBoost`, `SawBoost`; `Option.boost` > 1 — ток не обязателен, темп — `Option.Rate` |
| Какую руду и породу какой бур берёт | `MaterialDB.Grade` (последний параметр `Mine`) против `Option.grade`; текст «нужен … бур» — `DrillSystem.Needs`; кирка — `Upgrades.PickGrade`, `PickNodes` |
| Значок материала | `ToolIcons.Item(mat)`: форма по группе, цвет из таблицы |
| Карточка «Инфо» для нового здания | ветка в `InfoOverlay.Describe` |
| Монеты | `Market` (`Coins`, `Spend`), счётчик рисует `BuildUI`, приход — `MS.StepShots` |
| Список запасов справа | `BuildUI.DrawStock` |

## Механизмы
| Что | Где |
|---|---|
| Лесопилка (бывший верстак) и её рецепты | рецепт = строка в `Recipes.Sawmill` (`MS`); крафт — `MS.Craft`; рисунок — `DrawSawmill` (пилы — `SawAt`); панель — `BenchPanel` |
| Питомник: сколько веток, время | `Recipes.Nursery` (`MS`); горшки — `DrawBench` |
| Лесник: шаги, скорость, груз за рейс | `Forester.cs`: `StepForester` (состояния), `ForesterLoad`, `ForesterRoom`, `HeapRows`, размеры `ForesterW/H`; панель — `ForesterPanel` |
| Старый лесник: шаги, скорость, груз за рейс | `Planter.cs`: `StepPlanter`, `ClawSpeed`, `ClawLoad`, `SaplingRoom`, `MaxDrop`; место — `GroundUnder`; панель — `PlanterPanel` |
| Пневмотруба: сколько ест тока, скорость, цена | `TubeSystem.ItemWatts`, `Speeds`, `CubesPerIngot`, `MouthPrice` (`Tubes.cs`) |
| Рост дерева: время, стадии, вид | `Trees.cs`: `StageSeconds`, `Stages`, `Sizes`, `Shape`; без сборки — `-growth <с>` |
| Литейная машина | `Recipes.Caster`; приём расплава — `MS.TakeMelt` + ядро `SinkK`, чаша — `MS.Cup`; температура слитков — `HotShare`; рисунок — `DrawCaster` |
| Дробилка: что во что дробится, скорость | строка в `Recipes.Crusher` (`MS`): `Crush(из, во что, сколько, секунд)`; чего там нет, проходит насквозь; шаг — `StepCrusher`, доли лент — `CrusherGive`, рисунок — `DrawCrusher`, панель — `CrusherPanel` (`Crusher.cs`); `-crushtest` |
| Склад: вместимость, порты, фильтры | `MS.StorageCapacity`, `StoragePorts`, `StoragePanel`, `DrawStorage` |
| Магазин | `MS.DrawShop`, `ShopPanel`, спрос — `Market` |
| Как груз входит с ленты и выходит на ленту | `MS.Tick` → ядро `PortK` → `MS.OnPorts` |
| Форма тела механизма, зеркало (R) | `MS.Body`, `LayoutPorts` |
| Механизм сгорел, расплавился или разрушен | `Bodies.cs`: `Body.Look`, порог `Spare`; дальше `MS.Destroy` → `Empty`, у бура — `Remove`, у клапана — `ValveSystem.Update` |
| Сколько металла выходит из расплавленной постройки | `ShareOf` (`FluidSim.compute`) и `BC.PaidPerCube`; турбина — `FluidSim.PourWheel`; возврат за повреждённое — `Body.Kept`; `-melttest`, `paid=` |
| Сколько тепла даёт горящая постройка, как быстро по ней идёт огонь | цена куба — `BC.PaidPerCube` / `WallPaid`; `FIRE_CREEP`, `CREEP_COLD`, `CreepsOn` у `BurnK` (`FluidSim.compute`); `-fueltest` |
| Металл плавится слишком быстро или медленно | `Casing`, `MeltHeat` (`FluidSim.cs`), без сборки — `-set MeltHeat 6000`; `-melttest` |
| Бур | `DrillSystem.cs`: рейс — `Step`, в чашу — `Dump`, размеры — `BowlW`/`BowlH`, выходы — `PortCube`/`Foot`, панель — `App.DrawDrillPanel` |
| Турбина, колесо | `WheelSystem.cs`; удары частиц — `CollideWheel`, тепло — `WheelHeatK` (`sim`); насколько сильно толкает вода — `LiquidPush`, пар навстречу — `GasSweep` |

| Бур снимает мало за рейс, насколько ниже опускается голова на неровной жиле | `DrillSystem.Reach` (2 куба), выбор места — `Probe` (`lower`), низ выбуриваемого блока — `DigY`; `-drilltest` |
| Большой бур: ширина, цена, ток | `DrillSystem.BigW`, `BC.BigDrillOf` |
| Питомник и старый лесник: во сколько раз ускоряют ток и зола | `Boosted(…)`, `Fed(во сколько раз, золы на стадию, …)` в `BC`; зола — `Planter.cs`, поле `fed` |
| Большая турбина: насколько тяжелее и сильнее | `BigHeavy`, `BigPush`, `BigStiff`, `BigRows` (`WheelSystem.cs`), без сборки — `-bigk <тяжесть> <толчок> <трение>`; `-bigtest`, `-dynamo 2 -bigwheel` |
| Реактор: температура, до которой он доходит | `FissionHot` (`FluidSim.cs`), без сборки — `-set FissionHot 12000`; `-reactortest limit` |
| Реактор: с какого размера куча разгорается | `fission` и `neutronLoss` урана, `AIR_LOSS`, `WATER_LOSS`; `-reactortest heaps` |
| Сколько держится загрузка топлива | `FluidSim.FissionLife`, улучшение «Долгое топливо» — `FuelStep`, `FuelCosts` (`Upgrades.cs`); `-reactortest spent` |
| Урановые жилы: размер, глубина, сколько | строка `UraniumVein` в `world.json`; `-worldtest`, `-seedtest 40` |
| При скольких градусах горит графит | `Burn(ref t[id], 3100f, …)` в `Materials.cs`; выше дуги (`ArcT` 3000 в `Arcs.cs`), иначе её электроды сгорят |
| Привод: скорость, ход, сколько везёт | `DriveStep`, `DriveMin`/`DriveMax`, `DriveLoad` (`Drive.cs`; `LOAD_MAX` в `sim`) |
| Заслонка: скорость, длина, что толкает | `GateStep`, `GateMin`/`GateMax` (`Gate.cs`), толчок — `GateK` (`sim`) |
| Зеркала: мощность, предел от числа массивов | `MirrorHeat`, `MirrorStep` (`Mirrors.cs`), без сборки — `-mirrorheat <n>` |
| Охладитель: сила, наибольшая разница, холоднее чего не делает | `CoolerOf`, `CoolerColdest` (`Cooler.cs`) |

## Автоматика
| Что | Где |
|---|---|
| Новый прибор | `DeviceKind` в конец, `Setup.Of`, ветка в `Work` (`Signals.cs`), в `DrawPanel` и `About` (`SignalArt.cs`), строка `Device(…)` в `BC`, иконка — `ToolIcons.MakeDevices` |
| Чем ещё можно управлять сигналом | `ThingAt` (что под кликом), `Tell` (что с ним сделать), `Verb` (как это назвать) |
| Что датчик механизма умеет читать | `Readings` и `Gauge` (`Signals.cs`) |
| Дальность провода и датчика, цена, как часто считает | `WireReach`, `EyeReach`, `CubesPerIngot`, `Every`, `SenseEvery` |
| Что значит провод по умолчанию (включает, у турбины тормозит) | `Connect`; несколько проводов в одно место — `Goes` |

## Электричество
| Что | Где |
|---|---|
| **Напряжение, ступени** 100/500/2500 В | `Volts` (`PowerGrid.cs`); на какой ступени прибор — третье число в `Wired(ватты, …, ступень)` (`BC`) |
| **Провода**: сопротивление, сколько ампер держат, новый металл | таблица `Metals` (`PowerGrid.cs`), вид — `LookOf` (`PowerSystem.cs`), строка в `BC` |
| Потери: больше, меньше | `Metals[].ohm`; у трансформатора — `TrafoLoss` |
| Провод греется и плавится: как быстро, капли, обрыв | `WireTau`, `MeltSeconds`, `Melt`, `Drip`; порог обрыва — `Body.Spare` |
| **Трансформатор**: сколько ватт, до какой ступени, вид, почему не пропускает | `WattsOf`, `TopOf`, `Say`, `DrawTrafo` (`Transformers.cs`); ступени раздаёт `SetLevels` |
| **Выключатель**, предел тока, автомат | `Switch` (`PowerSystem.cs`), срабатывание — `Heat`, пределы в панели — `Limits` |
| «Не та ступень»: мало — стоит, много — плавится | `WrongLevel`, `Overvolt`, `Scorch` |
| Мощность динамо, сталь против железа, тормоз под нагрузкой | `PowerSystem`: `Gain`, `SteelGain`, `Brake`, `Rated` |
| Ёмкость аккумулятора, длина и цена провода | `CellRoom`, `WireReach`, `CubesPerIngot`; золотой, скорость заряда и отдачи — `RoomOf`, `TakesOf`, `GivesOf`, КПД — `CellKeeps` (`PowerGrid.cs`) |
| Новый потребитель | `watts` в `Option` (`Wired(…)` в `BuildCatalog`), `IPowered.Wants` и `Power`: скорость работы умножить на `Power` |
| Где зажим у постройки | `PowerSystem.DrillClamp` / `MachineClamp` / `WheelClamp` / `PoleClamp` |
| Цена из двух материалов | `Price2` (`BC`), в площадке — `also`/`alsoNeed`; менять только главный — `Site.half` |
| Вид «Ток»: напряжение, загрузка, потери, подписи | `PowerSystem.DrawNets`, `ShownColor`, `DrawLegend`; провода поверх всего — `FluidRenderer.BackOver` |

| Ветряк, сила ветра, ветер в дождь, простор | `Wind.cs`: `WindWatts`, `WindAt` (сам ветер), `RainWind`, `WindMost`, `HeightShare`, `LookAround` (лучи); рисунок — там же; `-windtest` |
| Фотоэлемент: сколько Вт, от какой температуры, сколько греется, при какой перестаёт | `Photo.cs`: `ShineHeat` (тепло света), `ShineGrow`, `ShineFrom`, `ShineBest` (доля в ток), `GainOf` (медь против золота), `CellTakes` (доля остатка, что греет), `CellFull` 60 и `CellDead` 250 °C, `ShineReach` 40 кубов; любое число пробуется без сборки: `-set CellTakes 0.2` |
| Рубильник, кабели, «проводимость», короткое замыкание | `Arcs.cs`: обход проводящих кубов по копии мира раз в `LookEvery`; что проводит — флаг `Conducts` (`Materials.cs`) |
| Дуга: длина, жар, ток | `ArcReach` (6 кубов), `ArcHeat`, `ArcT`, `ArcWatts` (`Arcs.cs`); тепло — ядро `ArcK` (`sim`), ванна с бокситом — `ARC_BATH` |
| Электроды, аноды: сколько служат, откуда берут новый кусок | `RodLasts`, `Feed` (`Arcs.cs`) |
| Боксит → алюминий под током | `arcTo` в `MatProps`, шанс — `ArcMelt`, радиус — `ArcRadius`; `-arctest`, `-alutest` |

## Вода, нефть, трубы
| Что | Где |
|---|---|
| Мазут второй раз в колонну, кокс, масло | `Refinery.cs`: `Again` (что выходит), `MazutBoil`, `BoilOf`, `ColumnPorts` (выход кокса); `-mazuttest` |
| «Этанол», этилен: из чего, с какой температуры, как быстро | `CrackFrom`, `CrackRate`, `Cracks(…)`, `BuildReactions` (`Materials.cs`); вспышка — `fireT` |
| Пластик: окно температур, скорость, тепло | `SetFrom`, `SetUpTo`, поля `setSeconds`, `setHeat`; правило — в `HeatApply` (`sim`); `-plastictest` |
| Газы в трубах, факел, газ в ёмкость | `PipeSystem.Gases`, `GasRise`, `GasFull` |
| Где лежат подземная вода и нефть, сколько в них | `world.json` → `deposits`; генерация — `WorldGen.DepositList`, остаток — `Deposits` |
| Скважина: скорость бурения и подачи, цена штанги, доля воды в нефти | `Wells.cs`: `UpdateWell`, `WellRate`, `RodCubes`, `WaterFirst`/`WaterLast` |
| Труба: скорость, цена, высота подъёма насоса, ток | `PipeSystem`: `Rate`, `CubesPerIngot`, `PumpLift`, `PumpWatts` |
| Водонапорная башня, сообщающиеся сосуды, напор, кто куда течёт, сифон, потери на длину | `Hydraulics.cs`: `Solve`, `Into`, `Outward`; числа — `LossLength`, `LossLeast`, `Siphon` |
| Фонтан: высота и сила струи | `PipeSystem.Jet`, `JetShare` |
| Уровень жидкости у конца трубы | `PipeSystem.Look` → ядро `LevelK` |
| Вентиль: закрыть трубу, фильтр в трубе, развилка воды и нефти | `PipeSystem.Tap`, `Accepts` (что пропустят дальше); панель — `DrawTapPanel` (`PipeArt.cs`); постройка — `PlaceTap` (`Piping.cs`) |
| Трубы, насосы и штанга плавятся от горячего | `PipeHeat.cs`: предел — `Holds` (медь 650, железо 920 °C); скважина — `MeltRods` (`Wells.cs`); `-lavatest` |
| Почему труба стоит или пуста (карточка трубы и вентиля) | `Hydraulics.cs`: `Why`, `Supplied` |
| Пунктир «досюда поднимется» | `DrawHead` (`PipeArt.cs`), при стройке — `LevelLine` (`Piping.cs`) |
| Скважина слабее с глубиной | `MachineSystem.WellPace`, `WellFull` (`Wells.cs`) |
| Новый вход или выход трубы у механизма | `FluidPort` в `LayoutFluids` (`Wells.cs`), бак — `Fluid` |
| Колонна: температуры, доли, скорость | `Refinery.cs`: `ColumnWarm`/`ColumnBest`/`ColumnHot`, `Shares`, `ColumnRate`, `BoilHeat` |
| Кокс → графит | `GraphiteFrom` (`Materials.cs`), то же правило обугливания `Smoulder` |
| Горелка: мощность, топливо, пламя | `BurnerPower`, `Fuels`; нагрев — `FlameK` (`sim`), жар огня под котлом — `BoilerGlow` |
| Новое жидкое топливо | строка в `MaterialDB`, `Fuels`, `PipeSystem.Liquids`, `ValveSystem.Liquids` |

## Логистика
| Что | Где |
|---|---|
| Лента: скорость и сколько везёт | `beltSpeed` материала; общий шаг — `FluidSim.ConveyorEvery`. Новая лента = материал в `belts` (`BC`) |
| Как едет груз, подъём по ступеням | `ConveyorK` (`sim`); вид — `ShadeSolid`, ветка `CELL_CONVEYOR` (`ren`) |
| Клапан, фильтр | `ValveSystem.cs`, маски `ValveMask`; проход частиц — `Integrate`, кубов — `PowderK`/`ConveyorK` |
| Дозатор: счёт, перенос недобранного, рывки | `DoserSystem.Update` (`credit`, `keep`), `DoseK` (`FluidSim.compute`) |
| Сколько угля нужно стали и как быстро | `Dissolve(Mat.MoltenMetal, Mat.CoalLump, …, 4f, 0.5f)`: части железа на уголь, доля в секунду |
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
| Видимость: запас хода 40 (день), 15/22 (лампы); воздух 1, вниз 0, порода 2 | `SightK` (`sim`), порог — `FluidSim.SeenLeast`; затемнение — `SightAt`, `Hidden`, `HiddenGround` (`ren`). Сбор невидимого запрещён через `ReadSeen` |
| Тепло, теплопроводность, остывание | `HeatInit/HeatDiffuse/HeatFinish`, частицы — `HeatApply` (`sim`) |
| Плавление кубов / застывание частиц | `MeltCells` / `HeatApply` |
| Сколько жара огня идёт в воздух, сколько вверх | `FlameAir`, `FLAME_REACH` в `BurnK` |
| Гроза: как часто, сколько молний, жар, притяжение | `world.json` → `rain.storm`; код — `Thunder.cs`: `PlanStrikes`, `Target`, `Hit`; вид — `Draw`, `Look`, туча — `Thunder` в `SkyColor`/`RainOver` (`ren`) |
| Ветер, конвекция, пар | `Air*K`, частицы — `windDrag` |
| Свет, небо, вода, лава, пламя | `ren`: `LightStep`, `SkyColor`, `FinalPass`, `Flames` |
| Режимы T (тепло) и Y (воздух) | `ViewMode` в `FinalPass` |
| Карта воздуха: рябь, стрелки, штрихи | `ren`: `AirField` (сглаживание, срок — `AirBlend` в `FluidRenderer`), `AirLines`, `AirArrow` |
| Вид пара: рябь, клубы, пена при кипении | `ren`: `GasSmooth` (срок — `GasBlend`), `fog` и `foam` в `FinalPass` |
| Сколько пара из воды, сколько тепла на пар | `MaterialDB.GasExpansion` (частиц пара из частицы воды и обратно), `SteamHeat` (тепло на частицу пара), `WaterCap` (теплоёмкость воды); вместе с ними — `MirrorHeat`, иначе зеркала не вскипятят; проверка — `-boiltest` (тока с загрузки дров и урана) и `-dynamo 2` несколько раз |
| Камера, клавиши | `App.HandleInput` |
| Частота кадров | `App.PaceFrames` |

## Чего пока нет (не искать)
Поворот чертежей, подогреваемые желоба — не сделаны.
