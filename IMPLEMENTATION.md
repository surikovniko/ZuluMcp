# ZuluMcp — реализация первой версии

Подробное описание к [ZULU_MCP_PLAN.md](../ZULU_MCP_PLAN.md). Код первой версии живёт в этом каталоге. Контракт вызовов сверен с [руководством программиста ZuluGIS](https://www.politerm.com/zuludoc/zuluax/index.html) и со сборками `C:\Program Files\ZuluGIS\ReferenceAssemblies`. Где руководство прямо задаёт аргумент, код следует ему. Метод, который есть только в метаданных interop и в руководстве не описан, в рабочий путь не входит.

Плагин — для ZuluGIS. Карту выбирает человек в запущенном ZuluGIS, плагин берёт активную. Имя города, путь к карте и имя файла слоя в плагин не входят. Проверка — на любой открытой тепловой сети: ZuluGIS 64-битная (`C:\Program Files\ZuluGIS\Zulu.exe`), карта активна.

## 1. Граница версии

Cursor читает и правит тепловой слой **открытой** карты через MCP. Какая карта открыта, решает человек в ZuluGIS. Плагин сидит внутри процесса ZuluGIS и ходит в объектную модель. Пока ZuluGIS не запущена, сокет `127.0.0.1:8765` закрыт, Cursor получает отказ соединения.

В первой версии есть девять команд:

| Команда MCP | Что делает |
|---|---|
| `zulu_status` | Имя открытой карты, имя теплового слоя, ключи его типов, версия Zulu, факт что слушаем порт |
| `zulu_list_objects` | Объекты теплослоя: `Sys`, тип, режим, имя |
| `zulu_get_object` | Карточка одного объекта по `Sys` |
| `zulu_set_fields` | Запись исходных полей |
| `zulu_add_section` | Участок между двумя уже стоящими узлами |
| `zulu_insert_node` | Врезка узла в существующий участок |
| `zulu_add_symbol` | Новая камера, потребитель или задвижка |
| `zulu_move_node` | Перенос узла |
| `zulu_delete_object` | Удаление объекта |

В первой версии нет:

- запуска расчёта ZuluThermo;
- чтения и записи `sqlite`, `b01` и остальных файлов открытого слоя;
- произвольного векторного слоя и второй теплосети «на выбор модели»;
- пароля и прослушивания не на `127.0.0.1`;
- отдельного процесса stdio;
- команды «сохранить карту»: документ сохраняет человек в ZuluGIS.

`Sys` в семантике и ключ графического объекта — одно и то же число: `IElement.Key`.

## 2. Почему сервер внутри процесса

ZuluGIS держит слой в памяти. Запись в `sqlite` или `b01` открытого слоя мимо карты теряется: при сохранении Zulu затирает файл своим состоянием. Снаружи к запущенному `Zulu.exe` по COM подключиться нельзя, отдельный процесс объектную модель не получит.

Поэтому:

1. Плагин — COM-класс на .NET 8 (`EnableComHosting`). Zulu создаёт его через `CoCreateInstance` по `clsid` из манифеста `.plugin`.
2. Вместе с собой класс поднимает HTTP MCP на `127.0.0.1:8765` и живёт до выхода из ZuluGIS.
3. Поток HTTP в Zulu ничего не вызывает. Он только передаёт делегат в главный поток, и уже тот трогает `IZulu`, слой и семантику.

Пока слой открыт, файлы слоя не открывать даже «только почитать». Карточку и список берём из объектной модели.

## 3. Тепловой слой открытой карты

Плагин узнаёт тепловой слой по именам типов на открытой карте. Имена ниже — роли ZuluThermo. Ключ в первой колонке — частый ключ типового шаблона; в код он не зашит. Рабочий `typeId` — это `IObjectType.Id` того типа, который на этом слое так называется. Файлы `*.b10`, `*.zb` и таблицы sqlite плагин не открывает и по имени файла слой не ищет.

| Ключ в типовом шаблоне | Имя типа | Графика | В командах первой версии |
|---|---|---|---|
| 1 | Источник | символ | чтение, запись исходных полей |
| 2 | Узел | символ | чтение, запись, новый символ, врезка, перенос, удаление |
| 3 | Потребитель | символ | то же |
| 4 | Насосная станция | символ | только чтение |
| 5 | Задвижка | символ | чтение, запись, новый символ, врезка, перенос, удаление |
| 6 | Участки | ломаная | чтение, запись, новый участок между узлами, удаление |
| 7 | Дросселирующий узел | символ | только чтение |
| 8 | ЦТП | символ | только чтение |
| 11 | Перемычка | символ | только чтение |
| 12 | Обобщенный потребитель | символ | только чтение |

«Насосная станция», «Дросселирующий узел», «ЦТП», «Перемычка» и «Обобщенный потребитель» для узнавания слоя не нужны. На слое их может не быть. Если они есть, первая версия их только читает. Ключи в таблице — частые ключи шаблона, для справки.

Режимы, которые команда создания ищет на открытом слое, если вызывающий не передал имя режима:

| Тип | Режим по умолчанию |
|---|---|
| Узел | `Тепловая камера` |
| Потребитель | `Работа` |
| Задвижка | `Открыта` |
| Участки | `Включен` |

Числовой `ModeId` не хардкодить. Его читаем у живого `IObjectMode` по имени. В типовом шаблоне имя режима задвижки бывает записано как `Закрыта ` с пробелом на конце — сравнение имён делать после `Trim()`. Нет такого имени на этом слое — отказ с именем типа, подстановка другого режима не делается.

В структуре теплового слоя описаны действия, которые Zulu выполняет сам, если вызвать штатную операцию, а не собирать её вручную (блок `EditActions`):

- `AddObject` — новая запись семантики пустая (`add_blank`);
- `InsertSymbol` — запись участка копируется, поле `L` делится, у нового символа пустая запись;
- `DeleteSymbol` — запись участка удаляется, `L` суммируется на оставшийся участок.

Эти действия — поведение редактора Zulu. Плагин на них рассчитывает, когда вызывает готовую операцию слоя. Сам в файлы он их не записывает.

## 4. Объектная модель, снятая с interop

Сборки: `Zulu.Interop.Zulu.dll`, `Zulu.Interop.ZuluLib.dll`, `Zulu.Interop.Zb.dll` в `ReferenceAssemblies`. Ниже то, что есть в метаданных и подтверждено руководством. Смысл параметров взят оттуда, а не подобран перебором.

Приложение и документ:

- `IZulu.ActiveMapDoc` → `IMapDoc`
- `IZulu.Version`, `IZulu.BuildNumber`
- `IZulu.ApplicationWindowHandle` — HWND главного окна
- `IZulu.OpenOutputChannel(name)` → `IOutputChannel.PutLine`
- `IZulu.LoadPlugin(name)`, `IZulu.LocatePlugin(name)` → `IPluginConnector`
- `IMapDoc.Name`, `IMapDoc.PathName`, `IMapDoc.Layers`, `IMapDoc.Undo`
- `ILayers.Active`, `ILayers.EditLayer`, `ILayers.Count`, `ILayers.GetItemByName`, `ILayers.GetItemByUserName`

Слой и объекты:

- `ILayer.UserName`, `ILayer.Name`, `ILayer.ObjectTypes`, `ILayer.Elements`, `ILayer.Bases`
- `ILayer.NetworkObjects[eNetworkObjectFilter]`
- `ILayer.GetIncidentElements(elemId, eIncidentRelationship)`
- `ILayer.OpenDatabase(baseId, queryName)` → `Zb.IZbDatabase`
- `ILayer.StartEdit()`, `ILayer.StopEdit()`, `ILayer.EditState`, `ILayer.GetLastErrorString()`
- `ILayer.AddSymbol(x, y, elemType, elemMode)` → `int` (новый ключ)
- `ILayer.AddPolyLine(line, style, elemType, elemMode)` → `int`
- `ILayer.InsertSymbol(elemId, num, insType, x, y, typeId, modeNum)` → `int`
- `ILayer.DeleteElement(elemId)`, `ILayer.ExcludeSymbol(elemId)`
- `IElement.Key`, `TypeID`, `ModeId`, `GraphType`, `GetXY`, `PolyLine`, `MoveToXY`, `Shift`
- `INetworkObject.Key`, `KeyBegin`, `KeyEnd`, `TypeID`, `ModeId`
- `INetworkObjects.GetItemByKey(elemId)` — чтение концов. `UpdateElem` в interop есть, в рабочий код не входит
- `IObjectType.Id`, `Name`, `BaseID`, `GraphicType`, `Modes`
- `IPolyLine.AddPoint(x, y)`, `GetX`, `GetY`, `NumTops`

Графика типа в объектной модели:

- `eObjGraphType.eSymbol = 1`, `eObjGraphType.ePolyline = 2`
- у уже лежащего объекта: `eElemGraphType.eGraphTypeTypedSymbol = 2`, `eElemGraphType.eGraphTypeTypedPolyline = 0`

Семантика через открытую базу слоя, не через файл:

- `IBases.ItemById(baseId)` → `IBaseInfo.Open()` → `IZbDatabase`
- `IZbDatabase.SelectByKey(key)` → `IZbDataset`
- `IZbDataset.FieldCount`, `GetFieldDef`, `GetFieldValueVar`, `FieldDisplayValue`, `Eof`
- `IZbDataset.GetFieldInfo(index).ReadOnly`, `.Book`, `.UserName`, `.Type`
- `IZbDatabase.UpdateBaseRecord(key, fields, values, count)` → `bool`
- `IZbDatabase.LastErrorString`
- `IZbBookInfo.GetDataset()`, `IZbBookInfo.SimpleBook`

`zbNameType`: `zbShortName = 0`. Имя колонки у `GetFieldDef(i).Name` — короткое (`Dpod`, `Sys`).

Фильтр сетевых объектов: `eNetworkVertices = 1`, `eNetworkArcs = 2`, `eNetworkAll = 3`. Элементы коллекции `NetworkObjects` нумеруются с 1. У ребра `KeyBegin` и `KeyEnd` — ключи узлов, у узла оба равны −1. `GetItemByKey` читает один объект. Метода записи концов в этой коллекции руководство не описывает. `UpdateElem` встречается в interop и в код не переносится: флагов у него в руководстве нет.

Что руководство фиксирует для команд первой версии:

| Вызов | Договор |
|---|---|
| `ConnectZuluPlugin(IPluginConnector)` | точка входа COM-модуля, возвращает `true`. Приложение — `connector.Zulu`. Снаружи `GetObject` к запущенному Zulu даёт ошибку 429 |
| `DisconnectZuluPlugin()` | Zulu вызывает перед выгрузкой. Здесь останавливается слушатель |
| `Lock()` | увеличивает счётчик блокировок соединения, модуль не выгружается после возврата из команды |
| `AddSymbol(x, y, typeId, modeId)` | id нового символа, при отказе −1. Код −18 — точка занята, −4 — тип не символьный, −16 — нет такого типа или номера режима |
| `AddPolyLine(line, style, typeId, modeId)` | id новой ломаной, при отказе −1. Меньше двух точек — код −5. Обычная запись соединяет линию с узлами сети, если вершины на них лежат |
| `InsertSymbol(elemId, num, insType, x, y, typeId, modeNum)` | режет участок. `num` с нуля: при `insType` 0 это номер отрезка, при 1 — номер вершины. `x`, `y` используются при `insType` 0. `modeNum` > 0 создаёт новый символ и метод возвращает его id, при отказе −1. Прежний id участка остаётся у одной половины, вторая половина получает новый id |
| `ExcludeSymbol` | символ, соединяющий два участка, удаляется, участки становятся одним объектом |
| `Shift(dx, dy, KeepLink, flags)` | `flags` 0 — обычный сдвиг в единицах слоя. `KeepLink` true сдвигает концы примыкающих участков. `flags` 4 означает другое: аргументы становятся абсолютной точкой центра, этот режим не используем |
| `StartEdit()` | счётчик захватов локального слоя. Первый успешный вызов возвращает 1, дальше 2, 3. Ноль — слой держит другой пользователь, `EditState` при захвате равен 1. `StopEdit` вызывается столько раз, сколько был успешный `StartEdit`. На серверный слой метод не действует |
| Режим | `ObjectMode.Id` и есть номер режима, нумерация с 1. Его принимают `AddSymbol`, `AddPolyLine`, `InsertSymbol`. `Modes.Item` с 1 либо по имени |

Координаты команд — единицы системы координат слоя: те же `double`, которые отдают `GetXY` и `IPolyLine.GetX`/`GetY` и которые принимают `AddSymbol`, `AddPolyLine`, `Shift`. Это не широта и не долгота. Вершины `PolyLine` нумеруются с 1 до `NumTops`. В `.b01` та же точка лежит как `int32` в единицах 0,001 м, но плагин `.b01` не читает и перевод единиц сам не делает. На прогоне одну известную камеру печатаем через `GetXY` и глазами сверяем с планом. Если окажется, что объектная модель отдаёт миллиметры, перевод добавляется в одном месте, в `PlanPoint`, а не в каждой команде.

## 5. Состав проекта

```
ZuluMcp/
  ZuluMcp.csproj
  Com/
    ZuluMcpPlugin.cs      класс, который создаёт Zulu
    StaQueue.cs           передача работы в главный поток
  Mcp/
    McpHost.cs            HttpListener, JSON-RPC, сессия
    ToolRegistry.cs       список и вызов команд
  Model/
    HeatLayer.cs          поиск теплослоя на активной карте
    FieldPolicy.cs        белый список исходных полей
    Semantics.cs          чтение и запись через IZbDatabase
    Geometry.cs           участок, врезка, символ, перенос, удаление
  Plugin/
    ZuluMcp.plugin
  IMPLEMENTATION.md
```

Один проект, одна сборка `ZuluMcp.dll`, рядом `ZuluMcp.comhost.dll` из `EnableComHosting`. Делить на библиотеки не нужно: плагин маленький, а граница «HTTP / главный поток» и так видна по `StaQueue`.

`ZuluMcp.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <EnableComHosting>true</EnableComHosting>
    <EnableWindowsTargeting>true</EnableWindowsTargeting>
    <RootNamespace>ZuluMcp</RootNamespace>
    <AssemblyName>ZuluMcp</AssemblyName>
    <Version>0.1.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <Reference Include="Zulu.Interop.Zulu">
      <HintPath>C:\Program Files\ZuluGIS\ReferenceAssemblies\Zulu.Interop.Zulu.dll</HintPath>
      <EmbedInteropTypes>true</EmbedInteropTypes>
      <Private>false</Private>
    </Reference>
    <Reference Include="Zulu.Interop.ZuluLib">
      <HintPath>C:\Program Files\ZuluGIS\ReferenceAssemblies\Zulu.Interop.ZuluLib.dll</HintPath>
      <EmbedInteropTypes>true</EmbedInteropTypes>
      <Private>false</Private>
    </Reference>
    <Reference Include="Zulu.Interop.Zb">
      <HintPath>C:\Program Files\ZuluGIS\ReferenceAssemblies\Zulu.Interop.Zb.dll</HintPath>
      <EmbedInteropTypes>true</EmbedInteropTypes>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```

`EmbedInteropTypes` вшивает типы в нашу сборку. Рядом с Zulu эти interop-dll класть не нужно: живые COM-объекты и так внутри процесса. `Private=false`, чтобы сборка не тащила их в выходной каталог.

Платформа только x64. `Zulu.exe` 64-битный, 32-битный comhost он не загрузит.

Сборка:

Команды ниже запускаются из корня репозитория. Каталог исходников — `ZuluMcp`, это не имя карты и не имя города.

```powershell
dotnet build .\ZuluMcp\ZuluMcp.csproj -c Release
```

В `bin\Release\net8.0-windows\` должны лежать `ZuluMcp.dll`, `ZuluMcp.deps.json`, `ZuluMcp.runtimeconfig.json` и `ZuluMcp.comhost.dll`.

## 6. COM-класс и манифест

COM-модуль подключается так, как описано в руководстве. Zulu смотрит теги в порядке `clsid`, `progid`, `module`. `module` — путь для библиотеки с экспортируемыми функциями. У этого плагина заданы `clsid` и `progid`, экземпляр создаётся через `CoCreateInstance`, файл находит регистрация comhost. Имя метода COM пишется как есть, без суффикса `@N`.

Наши идентификаторы, их не менять между сборками:

- ProgID: `ZuluMcp.Plugin`
- CLSID: `{A7C3E1B4-5D28-4F0A-9C61-2B8E4D6F0A13}`
- подключение: `ConnectZuluPlugin`
- отключение: `DisconnectZuluPlugin`
- команда меню: `Ping`

`Plugin\ZuluMcp.plugin`:

```xml
<?xml version="1.0" encoding="UTF-8"?>
<zuluplugin version="8.0" xmlns="http://politerm.com/schemas/zuluplugin">
  <plugin id="ZuluMcp"
          name="Zulu MCP"
          description="MCP-доступ к открытой карте ZuluGIS"
          copyright="ZuluMcp"
          autorun="Ping">
    <progid>ZuluMcp.Plugin</progid>
    <clsid>{A7C3E1B4-5D28-4F0A-9C61-2B8E4D6F0A13}</clsid>
    <commands>
      <command id="Ping"
               name="Zulu MCP"
               description="Показать, что MCP слушает 127.0.0.1:8765">
        <method name="Ping"/>
        <categories>task</categories>
      </command>
    </commands>
  </plugin>
</zuluplugin>
```

Класс:

```csharp
namespace ZuluMcp.Com;

[ComVisible(true)]
[Guid("A7C3E1B4-5D28-4F0A-9C61-2B8E4D6F0A13")]
[ProgId("ZuluMcp.Plugin")]
[ClassInterface(ClassInterfaceType.AutoDual)]
public sealed class ZuluMcpPlugin
{
    static readonly object Gate = new();
    static PluginHost? _host;

    public bool ConnectZuluPlugin(Zulu.IPluginConnector connector)
    {
        lock (Gate)
        {
            _host ??= PluginHost.StartOnThisThread(connector.Zulu);
            connector.Lock();
        }
        return true;
    }

    public void DisconnectZuluPlugin()
    {
        lock (Gate)
        {
            _host?.Stop();
            _host = null;
        }
    }

    public bool Ping()
    {
        lock (Gate)
        {
            if (_host == null)
                return false;
            _host.Report();
            return true;
        }
    }
}
```

`ConnectZuluPlugin` — метод подключения из руководства: аргумент `IPluginConnector`, возврат `true`. Приложение берётся из `connector.Zulu`. `Lock()` в этом же вызове удерживает модуль после возврата, иначе Zulu выгружает его, как только команда закончилась. `GetActiveObject` и `LocatePlugin` для поиска приложения не используются: руководство прямо говорит, что снаружи `GetObject` завершается ошибкой 429.

`Ping` — простой метод команды COM: без аргументов, возвращает `bool`. Он пишет строку в журнал и второй сервер не поднимает. Атрибут `autorun="Ping"` загружает модуль при старте Zulu и сразу вызывает `Ping`, так что порт открыт без щелчка по меню. Пункт «Задачи» остаётся, повторный `Ping` только повторяет строку.

`DisconnectZuluPlugin` останавливает слушатель. Возврат `false` из `ConnectZuluPlugin` обрывает подключение, поэтому отказ занять порт туда не кладётся: он пишется в канал вывода, а метод всё равно возвращает `true`, чтобы строка с `netsh` не исчезла вместе с выгруженным модулем.

Установка (нужны права администратора, каталог Zulu лежит в `Program Files`):

```powershell
$src = ".\ZuluMcp\bin\Release\net8.0-windows"
$zulu = "C:\Program Files\ZuluGIS"
Copy-Item "$src\ZuluMcp.dll","$src\ZuluMcp.deps.json","$src\ZuluMcp.runtimeconfig.json","$src\ZuluMcp.comhost.dll" $zulu
New-Item -ItemType Directory -Force "$zulu\Plug-Ins\ZuluMcp" | Out-Null
Copy-Item ".\ZuluMcp\Plugin\ZuluMcp.plugin" "$zulu\Plug-Ins\ZuluMcp\"
regsvr32 /s "$zulu\ZuluMcp.comhost.dll"
netsh http add urlacl url=http://127.0.0.1:8765/ user=$env:USERDOMAIN\$env:USERNAME
```

Регистрируется именно comhost (`regsvr32`), не `regasm`. Путь в реестре `InprocServer32` должен совпадать с файлом, который лежит рядом с `Zulu.exe`. Чужие манифесты в `Plug-Ins\Politerm` не трогать.

Проверка шага 1: Zulu перезапущен, в меню задач есть «Zulu MCP», и без щелчка по нему в окне вывода уже есть строка `ZuluMcp слушает http://127.0.0.1:8765/mcp` — это `autorun`. Если пункта нет или строки нет, смотреть журнал Windows на ошибку загрузки comhost (часто это несовпадение разрядности или отсутствие runtime .NET 8).

## 7. Главный поток

COM-объект слоя живёт в STA главного потока Zulu. Вызов `ILayer` с потока `HttpListener` либо падает, либо портит документ. Очередь создаётся внутри `ConnectZuluPlugin`, то есть на том потоке, на котором Zulu подключил плагин.

`StaQueue` — скрытое окно. `SendMessage` с другого потока выполняет делегат в `WndProc` окна, то есть на потоке-создателе.

```csharp
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace ZuluMcp.Com;

sealed class StaQueue : NativeWindow
{
    const int WM_RUN = 0x8000 + 71;
    readonly int _uiThread = Environment.CurrentManagedThreadId;
    readonly ConcurrentDictionary<int, Action> _jobs = new();
    int _next;

    public StaQueue()
    {
        var cp = new CreateParams
        {
            Caption = "ZuluMcp.Sta",
            Parent = (IntPtr)(-3) // HWND_MESSAGE
        };
        CreateHandle(cp);
    }

    public T Invoke<T>(Func<T> work)
    {
        if (Environment.CurrentManagedThreadId == _uiThread)
            return work();

        T result = default!;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        Post(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        });
        done.Wait();
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    void Post(Action action)
    {
        int id = Interlocked.Increment(ref _next);
        _jobs[id] = action;
        SendMessage(Handle, WM_RUN, (IntPtr)id, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_RUN && _jobs.TryRemove(m.WParam.ToInt32(), out var action))
            action();
        else
            base.WndProc(ref m);
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
```

Нужны `using System.Windows.Forms` (тип `NativeWindow`) и в csproj рамка `net8.0-windows`, `UseWindowsForms` включать только если `NativeWindow` не находится транзитивно. Проще добавить `<UseWindowsForms>true</UseWindowsForms>`: форма нам не нужна, нужен `NativeWindow`.

Правила очереди:

- Слой, элемент, датасет, `Undo` — только внутри `Invoke`.
- HTTP-поток берёт один общий `SemaphoreSlim(1, 1)` **до** `Invoke` и отпускает после. Главный поток этот семафор не берёт. Иначе `SendMessage` и ожидание семафора на UI взаимно встанут.
- Внутрь `Invoke` не класть `Thread.Sleep` и не ждать сетевой ответ. Zulu в это время не рисует окно.
- Ошибка COM ловится на главном потоке, наружу уходит текст `GetLastErrorString()` плюс сообщение исключения. Сырой `HRESULT` пишется в канал вывода, в ответ MCP — короткая фраза на русском.

Канал вывода:

```csharp
void Report()
{
    var channel = _zulu.OpenOutputChannel("ZuluMcp");
    channel.Title = "Zulu MCP";
    channel.PutLine("ZuluMcp слушает http://127.0.0.1:8765/mcp");
}
```

Туда же каждая неудачная команда: имя, `Sys`, текст. Успешные чтения в журнал не пишем, чтобы не забить окно вывода списком всей сети.

## 8. HTTP MCP

Транспорт — Streamable HTTP, один URL `http://127.0.0.1:8765/mcp`. Слушаем префикс `http://127.0.0.1:8765/`, любой другой путь — 404. `0.0.0.0` и имя машины не биндить.

Cursor подключает сервер так (`mcp.json` пользователя, в репозиторий слойa его не класть):

```json
{
  "mcpServers": {
    "zulu": {
      "url": "http://127.0.0.1:8765/mcp"
    }
  }
}
```

Отдельной команды запуска нет: процесс — это сам Zulu.

Поддерживаемые ревизии протокола: `2025-03-26` и `2025-06-18`. В ответе `initialize` возвращаем ту, которую прислал клиент, если она из этого списка. Если прислана другая — возвращаем `2025-03-26`, клиент повторит `initialize`.

Методы JSON-RPC, которые сервер обслуживает:

| Метод | HTTP |
|---|---|
| `initialize` | 200 и JSON-RPC ответ, заголовок `Mcp-Session-Id` |
| `notifications/initialized` | 202, тела нет |
| `ping` | 200, `result: {}` |
| `tools/list` | 200, список команд |
| `tools/call` | 200, `result.content`, даже когда команда не смогла выполниться |
| остальное | JSON-RPC error `-32601` |

Запрос:

```http
POST /mcp HTTP/1.1
Host: 127.0.0.1:8765
Accept: application/json, text/event-stream
Content-Type: application/json
MCP-Protocol-Version: 2025-06-18
Mcp-Session-Id: 3f1c0b4e

{"jsonrpc":"2.0","id":1,"method":"tools/list"}
```

Ответ одной пачкой `Content-Type: application/json`. Поток SSE не открываем: сервер сам ничего не шлёт. `GET /mcp` и `DELETE /mcp` отвечают `405`.

`initialize`:

```json
{
  "jsonrpc": "2.0",
  "id": 1,
  "result": {
    "protocolVersion": "2025-06-18",
    "capabilities": { "tools": { "listChanged": false } },
    "serverInfo": { "name": "zulu-mcp", "version": "0.1.0" }
  }
}
```

Сессия одна на процесс Zulu. Идентификатор — GUID, выданный в первом `initialize`, дальше обязателен заголовок `Mcp-Session-Id`. Чужая сессия — `404`. Уведомления (`id` нет) телом не отвечают.

Проверки до разбора JSON:

- удалённый адрес не `127.0.0.1` — соединение закрыть (префикс HttpListener и так локальный, проверка остаётся);
- заголовок `Origin`, если он есть, равен `http://127.0.0.1:8765` или `http://localhost:8765`;
- `Accept` содержит `application/json`.

Пароля нет. Любой локальный процесс может вызвать команду, пока Zulu открыт. Это граница первой версии, в журнале старта она написана одной строкой, чтобы её было видно.

Каркас приёма:

```csharp
sealed class McpHost
{
    readonly HttpListener _listener = new();
    readonly StaQueue _sta;
    readonly ToolRegistry _tools;
    readonly string _session = Guid.NewGuid().ToString("N");

    public McpHost(StaQueue sta, ToolRegistry tools)
    {
        _sta = sta;
        _tools = tools;
        _listener.Prefixes.Add("http://127.0.0.1:8765/");
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(Loop);
    }

    async Task Loop()
    {
        while (_listener.IsListening)
        {
            var ctx = await _listener.GetContextAsync();
            _ = Task.Run(() => Serve(ctx));
        }
    }

    void Serve(HttpListenerContext ctx)
    {
        using (ctx.Response)
        {
            if (!IsLocalMcp(ctx.Request))
            {
                ctx.Response.StatusCode = 404;
                return;
            }
            var message = ReadJson(ctx.Request);
            if (message is Notification n)
            {
                ctx.Response.StatusCode = 202;
                return;
            }
            var response = Dispatch((Request)message);
            WriteJson(ctx.Response, response, _session);
        }
    }
}
```

`tools/call` выполняет работу так:

```csharp
ToolResult Call(string name, JsonElement arguments)
{
    var tool = _tools.Find(name);
    return _sta.Invoke(() => tool.Execute(arguments));
}
```

Разбор JSON и сборка ответа остаются на потоке HTTP. В `Execute` аргументы уже разобраны в обычные значения (`int`, `string`, `double`, словарь полей).

Ответ успешной команды — JSON-RPC `result`, внутри текст JSON:

```json
{
  "jsonrpc": "2.0",
  "id": 7,
  "result": {
    "content": [
      { "type": "text", "text": "{\"map\":\"…\",\"layer\":\"…\"}" }
    ],
    "isError": false
  }
}
```

Команда, которая не стала менять слой (нет карты, чужое поле, нет такого `Sys`), тоже возвращает HTTP 200 и JSON-RPC `result`, с `isError: true` и одной фразой в `content[0].text`. Так Cursor показывает её как ошибку инструмента, а транспорт остаётся живым.

Ошибки самого протокола, не команды:

| Ситуация | code |
|---|---|
| тело не JSON | `-32700` |
| нет `jsonrpc: "2.0"` или нет метода | `-32600` |
| метод не наш | `-32601` |
| у `tools/call` нет `name` | `-32602` |
| исключение мимо `ToolError` | `-32603` |

Свой тип для ожидаемых отказов:

```csharp
sealed class ToolError : Exception
{
    public ToolError(string message) : base(message) { }
}
```

`Execute` ловит `ToolError` и ставит `isError`. Любое другое исключение тоже становится `isError` (слой уже мог частично измениться — для геометрии это отдельно закрыто `Undo` в разделе 16), а полный текст исключения пишется в канал «ZuluMcp».

## 9. Поиск теплослоя

Каждая команда заново берёт активную карту. Ссылку на `ILayer` между запросами не кэшировать: пользователь мог закрыть карту.

```csharp
sealed class HeatLayer
{
    static readonly string[] RequiredNames =
    {
        "Источник", "Узел", "Потребитель", "Задвижка", "Участки",
    };

    public ILayer Layer { get; }
    public IReadOnlyDictionary<string, IObjectType> Types { get; }

    HeatLayer(ILayer layer, Dictionary<string, IObjectType> types)
    {
        Layer = layer;
        Types = types;
    }

    public int Id(string typeName) => Types[typeName].Id;

    public static HeatLayer Require(Zulu.IZulu zulu)
    {
        var map = zulu.ActiveMapDoc
            ?? throw new ToolError("Нет активной карты.");

        HeatLayer? matched = null;
        for (short i = 0; i < map.Layers.Count; i++)
        {
            var layer = map.Layers.Item(i);
            if (!TryRead(layer, out var types))
                continue;
            if (matched != null)
                throw new ToolError(
                    "На карте больше одного теплового слоя. Оставьте активным один.");
            matched = new HeatLayer(layer, types);
        }

        if (matched == null)
            throw new ToolError("На активной карте нет теплового слоя. Ничего не изменено.");

        return matched;
    }

    static bool TryRead(ILayer layer, out Dictionary<string, IObjectType> types)
    {
        types = new(StringComparer.Ordinal);
        var all = layer.ObjectTypes;
        for (int i = 0; i < all.Count; i++)
        {
            var type = all.GetItemByIndex(i);
            types[type.Name.Trim()] = type;
        }
        return RequiredNames.All(types.ContainsKey);
    }
}
```

Индексация `ILayers.Item` в interop объявлена как `get_Item(Int16)`. На первом запуске `zulu_status` печатает в журнал число слоёв и имя каждого: если `Item` окажется 1-based и бросит на нуле, цикл поправляется здесь и только здесь.

Слой подходит, когда на нём есть все пять имён. Числовые ключи при этом какие угодно: их потом отдаёт `HeatLayer.Id`. Если подходящих слоёв несколько, команда возвращает ошибку и ничего не меняет. Имя файла слоя и имя карты в выбор не входят.

Режим по имени:

```csharp
static IObjectMode RequireMode(IObjectType type, string modeName)
{
    var modes = type.Modes;
    for (int i = 1; i <= modes.Count; i++)
    {
        IObjectMode mode = modes.Item(i);
        if (string.Equals(mode.Name.Trim(), modeName.Trim(), StringComparison.OrdinalIgnoreCase))
            return mode;
    }
    throw new ToolError($"У типа «{type.Name}» нет режима «{modeName}».");
}
```

`Modes.Item` по руководству принимает номер с 1 или имя режима. Цикл идёт с 1 и сравнивает имя после `Trim()`, потому что в шаблоне у имени бывает хвостовой пробел. `ObjectTypes.GetItemByIndex` в примерах руководства нумеруется с 0. `ObjectTypes.Item` принимает и id, и имя типа. `mode.Id` передаётся в `AddSymbol`, `AddPolyLine` и `InsertSymbol` как номер режима. На шаге 2 журнал печатает `Id` и `Name` режимов пяти типов и сверяет, что `Item(id)` и `Item(name)` — один и тот же режим.

## 10. Чтение семантики

База берётся у типа объекта: `type.BaseID`, затем `layer.OpenDatabase(baseId, "Основной")`. Запрос по умолчанию в описателях называется `Основной`. Пример руководства открывает базу с пустой строкой запроса: `OpenDatabase(baseId, "")`. Если имя `Основной` на существующем `Sys` даёт пустой набор, второй попыткой идёт пустая строка, третьей — `BaseInfo.Open()`. В код остаётся та, которая прочитала строку. `SynchronizeDatabase` для этого не вызывается: флаг 2 создаёт пустые записи всем объектам без строки, а не одному новому ключу.

Ключ записи — `Sys` элемента.

```csharp
sealed class Semantics
{
    readonly IZbDatabase _db;

    public IZbDataset? Read(int sys)
    {
        var ds = _db.SelectByKey(sys);
        if (ds == null || ds.Eof)
            return null;
        return ds;
    }

    public object? Value(IZbDataset ds, string field)
    {
        int index = IndexOf(ds, field);
        return index < 0 ? null : ds.GetFieldValueVar(index);
    }

    public static int IndexOf(IZbDataset ds, string field)
    {
        for (int i = 0; i < ds.FieldCount; i++)
        {
            if (ds.GetFieldDef(i).Name == field)
                return i;
        }
        return -1;
    }
}
```

Карточка отдаёт по каждому полю:

- `name` — короткое имя колонки;
- `title` — `IZbFieldInfo.UserName`;
- `value` — `GetFieldValueVar` (для справочника это ключ `record`, не подпись);
- `display` — `FieldDisplayValue` (подпись справочника, если она есть);
- `writable` — поле входит в белый список этого типа и `ReadOnly == false`.

Объект есть на слое, а `SelectByKey` пустой: карточка возвращает геометрию и `"semantics": null`. Запись в этом случае отказывается (`семантика не создана`) и строку не добавляет. Строка без объекта в список не попадает: обходим `IElements`, а не таблицы.

Новая строка появляется вместе с новым графическим объектом. `AddSymbol`, `AddPolyLine` и `InsertSymbol` сами её не гарантируют: после создания ключа команда вызывает `AppendBlankByKeySet` и только потом пишет поля. Набор ключей передаётся строкой с `zbkoStrings` (2). Вторым аргументом нельзя передавать `1`: это `zbkoBinaryFile`, Zulu открывает файл вместо ключа. `SelectByKey` после чтения отпускается (`ReleaseComObject`): открытый набор блокирует следующую вставку, и каждый второй новый объект откатывается с «Семантика нового объекта не создана». `zulu_set_fields` для объекта, у которого графика уже есть, а строки нет, создаёт пустую строку тем же вызовом и затем пишет поля. Строку без графического объекта по-прежнему не создавать.

`AppendBaseRecord` и `UpdateBaseRecord` без ключа не вызывать. `ExecSQL` по слою не вызывать.

## 11. Белый список полей

Пишем только исходные данные теплового слоя ZuluThermo. Результат расчёта команда не принимает: ни обнулить, ни «записать то же самое». Список ниже — единственные имена, которые `zulu_set_fields` передаёт в `UpdateBaseRecord`. Список общий для любого слоя с этими типами: он не снят с одной карты и не зависит от города. Ключ списка — имя типа на открытом слое, не шаблонный номер. Имени нет в списке типа — отказ на всю команду, до записи. Одно чужое поле среди правильных отменяет всю пачку.

Общие отказы, даже если имя случайно совпало:

- `Nist`, `Sist`, `Time`, `Dist`;
- имя начинается с `G` и дальше расход (`Gpod`, `Gto_r`, `Gu_r`, `Gt_pod`, `Gt_obr`, `Gperem`, `Glimit` у источника тоже не пишем: его нет в списке источника);
- `H_pod`, `H_obr`, `Ppod`, `Pobr`, `Hstat`, `Hstat_out`, `Tb`;
- имя кончается на `_t` (`T1_t`, `Tpod`, `Tobr`, `Ht_ras` сюда не входит — у него другое правило, см. источник);
- шайбы и сопла наладки: имена с префиксами `Dshb`, `Nshb`, поле `Nel_r`, `Dsop_r`.

`H_ras` у источника — исходный располагаемый напор, его писать можно. `H_ras` у любого другого типа — результат, его писать нельзя. Поэтому список положительный, по типам, а не «все, кроме `_t`».

### Участки

| Поле | Смысл | Единица и проверка |
|---|---|---|
| `L` | длина | метры, только если вызывающий передал число. Из вершин не считать |
| `Dpod`, `Dobr` | внутренний диаметр | метры. Меньше или равно 0 и больше или равно 2 — отказ с текстом «диаметр в метрах, например 0.1» |
| `Ke_pod`, `Ke_obr` | шероховатость | миллиметры. Новая сталь — 0.5. Подставлять 0.5 самим нельзя |
| `Kz_pod`, `Kz_obr` | коэффициент местных потерь | 1.0 без надбавки, 1.1–1.2 если местные неизвестны. Подставлять самим нельзя |
| `Ke_con_pod`, `Ke_con_obr` | шероховатость конструкторского расчёта | миллиметры. Колонки может не быть — тогда отказ «нет поля», а не создание колонки |

Для режима тепловых потерь принимаются `Zarost_pod`, `Zarost_obr`, `Texp_nad`, `Proklad`, `Norma`, `Use_pod`, `Use_obr`, `Kpoprav`, `Kpop_obr`, `Dw_pod`, `Dw_obr`, `UseNorma`, `Grunt`, `Hzal`, `Izol_pod`, `Izol_obr`, `Wizol_pod`, `Wizol_obr`, `Tex_pod`, `Tex_obr`, `S`, `Hkanal`, `Wkanal`, `Q1_pod`, `Q1_obr`. В гидравлический расчёт без теплопотерь их не подставлять.

`Begin_uch` и `End_uch` принимаются. Это текст: имена начала и конца из таблицы участков. Если задвижка делит участок на два, оба куска получают эти же имена. Топологию держат `KeyBegin` и `KeyEnd`.

### Потребитель

Обязательные для гидравлики: `Adres`, `Name`, `N_schem`, `H_geo`, `Hzdan`, `Qo_r`, `Qsv_r`, `Qgv_sred`, `T1_r`, `T3_r`, `T2_r`, `Tvso_r`, `Hso_r`. При ненулевой вентиляции ещё `Tvsv_r`, `Tnsv_r`, `T2sv_r`, `Hsv_r`. При ненулевом ГВС ещё `Thv`, `Tgv`.

Там же принимаются исходные поля регуляторов, независимого присоединения и установленного элеватора: `Njil`, `Kso`, `Ksv`, `Kgv`, `Kb`, `Tvso_n`, `Hso_zapas`, `Regul_G`, `Regul_G_kvs`, `Gso_otn_max`, `Gso_max`, `Klapan_sv`, `Regul_T`, `Regul_T_kvs`, `Kcirc`, `Hcirc`, `Hpump_gvs`, `Tcirc`, `Pmax_obr`, `Pmax_gvs`, `Nsec_so`, `Hsec_so`, `Ngr_so`, `T1to_so`, `T2r_obr`, `Nel_u`, `Dsop_u`, `Regul_H`, `Regul_H_val`, `Regul_H_kvs`. Рекомендуемые элеватор и сопло (`Nel_r`, `Dsop_r`) и шайбы из наладки не принимаются.

`N_schem` — ключ справочника (`record`), целое число. Строку-подпись команда не принимает и не ищет по справочнику: в карточке уже есть и `value`, и `display`.

Нагрузки у каждого дома свои. Команда не растирает одно значение на несколько `Sys`: в аргументах один `sys`.

### Источник

`Name`, `T1_r`, `Tnv_r`, `H_ras`, `H_geo`, `TGraph`.

Температура подачи и располагаемый напор сети задаются здесь. `TGraph` в описателе — текст с кнопкой выбора, не числовой справочник. Пишем строку, которую прислал вызывающий.

### Узел

`Name`, `H_geo`.

### Задвижка

`Name`, `Mark_pod`, `Mark_obr`, `Dpod`, `Dobr`, `Per_pod`, `Per_obr`, `H_geo`.

`Dpod` и `Dobr` здесь — условный диаметр в метрах, та же проверка «больше или равно 2 — отказ». `Per_pod` и `Per_obr` — степень открытия, число как в карточке, без пересчёта процентов.

Тип, имени которого нет в списке выше, в `zulu_set_fields` всегда отказ: `для этого типа запись в первой версии не открыта`.

Поле из белого списка, у которого `IZbFieldInfo.ReadOnly == true`, тоже отказ. Серый фон ячейки в `.zb` сам по себе признаком результата не считаем: у `L` серая ячейка, и при этом длину можно задать явно.

Реализация политики:

```csharp
static class FieldPolicy
{
    static readonly Dictionary<string, string[]> Allow = new(StringComparer.Ordinal)
    {
        ["Источник"] = new[] { "Name", "T1_r", "Tnv_r", "H_ras", "H_geo", "TGraph" },
        ["Узел"] = new[] { "Name", "H_geo" },
        ["Потребитель"] = new[]
        {
            "Adres", "Name", "N_schem", "H_geo", "Hzdan",
            "Qo_r", "Qsv_r", "Qgv_sred", "Njil", "Kso", "Ksv", "Kgv", "Kb",
            "T1_r", "T3_r", "T2_r", "Tvso_r", "Tvso_n", "Hso_r", "Hso_zapas",
            "Regul_G", "Regul_G_kvs", "Gso_otn_max", "Gso_max",
            "Klapan_sv", "Tvsv_r", "Tnsv_r", "T2sv_r", "Hsv_r",
            "Regul_T", "Regul_T_kvs", "Kcirc", "Hcirc", "Hpump_gvs", "Tcirc", "Thv", "Tgv",
            "Pmax_obr", "Pmax_gvs",
            "Nsec_so", "Hsec_so", "Ngr_so", "T1to_so", "T2r_obr",
            "Nel_u", "Dsop_u",
            "Regul_H", "Regul_H_val", "Regul_H_kvs",
        },
        ["Задвижка"] = new[] { "Name", "Mark_pod", "Mark_obr", "Dpod", "Dobr",
                      "Per_pod", "Per_obr", "H_geo" },
        ["Участки"] = new[]
        {
            "L", "Dpod", "Dobr", "Ke_pod", "Ke_obr", "Kz_pod", "Kz_obr", "Ke_con_pod", "Ke_con_obr",
            "Zarost_pod", "Zarost_obr", "Texp_nad",
            "Proklad", "Norma", "Use_pod", "Use_obr", "Kpoprav", "Kpop_obr",
            "Dw_pod", "Dw_obr", "UseNorma", "Grunt", "Hzal",
            "Izol_pod", "Izol_obr", "Wizol_pod", "Wizol_obr", "Tex_pod", "Tex_obr",
            "S", "Hkanal", "Wkanal", "Q1_pod", "Q1_obr",
        },
    };

    public static void Validate(string typeName, IReadOnlyDictionary<string, object?> fields, IZbDataset sample)
    {
        if (!Allow.TryGetValue(typeName, out var allowed))
            throw new ToolError("Для этого типа запись в первой версии не открыта.");

        foreach (var (name, value) in fields)
        {
            if (!allowed.Contains(name))
                throw new ToolError($"Поле {name} не записывается.");
            int index = Semantics.IndexOf(sample, name);
            if (index < 0)
                throw new ToolError($"Нет поля {name}.");
            if (sample.GetFieldInfo(index).ReadOnly)
                throw new ToolError($"Поле {name} только для чтения.");
            CheckUnits(name, value);
            CheckBook(sample.GetFieldInfo(index), value);
        }
    }
}
```

`CheckUnits` для `Dpod` и `Dobr`: значение приводится к `double`, вне интервала `(0, 2)` — `ToolError`. `CheckBook`: если `field.Book != null`, значение должно быть целым (JSON number без дробной части). Подпись из справочника не резолвим.

Пустая пачка полей — отказ `нечего записывать`, вызов `UpdateBaseRecord` не делается.

## 12. Запись исходных полей

Один вызов `UpdateBaseRecord` на всю пачку. Предварительно `Validate`. Затем читаем те же поля ещё раз и кладём их в ответ: так видно, что в объекте лежит именно переданное значение.

```csharp
public IReadOnlyDictionary<string, object?> Write(
    int sys, string typeName, IReadOnlyDictionary<string, object?> fields)
{
    var before = Read(sys) ?? throw new ToolError("Семантика не создана.");
    FieldPolicy.Validate(typeName, fields, before);

    var names = fields.Keys.ToArray();
    var values = names.Select(n => fields[n]).ToArray();
    object nameVariant = names;
    object valueVariant = values;

    bool ok = _db.UpdateBaseRecord(sys, nameVariant, valueVariant, names.Length);
    if (!ok)
        throw new ToolError(string.IsNullOrWhiteSpace(_db.LastErrorString)
            ? "Запись полей не прошла."
            : _db.LastErrorString);

    var after = Read(sys) ?? throw new ToolError("Запись прошла, запись объекта не читается.");
    var echo = new Dictionary<string, object?>();
    foreach (var name in names)
        echo[name] = Value(after, name);
    return echo;
}
```

Порядок внутри команды `zulu_set_fields`:

1. Разобрать `sys` и объект `fields`. Лишние аргументы игнорируются, отсутствующий `sys` — ошибка протокола команды.
2. Найти элемент. Нет элемента — `нет объекта Sys …`, база не открывается.
3. Открыть базу типа, прочитать строку, проверить белый список.
4. Записать и перечитать.
5. Вернуть `{ "sys", "typeId", "written", "values" }`. `written` — число имён в пачке.

Команда не спрашивает подтверждения. Вызов и есть подтверждение.

`L` из этой команды пишется как любое другое разрешённое поле, если оно есть в пачке. Команды геометрии сами `L` из длины ломаной не заполняют. Исключение одно: запасной путь врезки, и оно описано в разделе 18.

## 13. Контракт команд чтения

### `zulu_status`

Аргументов нет.

```json
{
  "zuluVersion": "…",
  "build": 0,
  "map": "…",
  "mapPath": "…",
  "layer": "…",
  "layerUserName": "…",
  "types": [
    { "name": "Источник", "id": 0 },
    { "name": "Узел", "id": 0 },
    { "name": "Потребитель", "id": 0 },
    { "name": "Задвижка", "id": 0 },
    { "name": "Участки", "id": 0 }
  ],
  "objectCount": 0,
  "listening": "http://127.0.0.1:8765/mcp"
}
```

`map`, `mapPath`, `layer` — то, что сейчас открыто. `types[].id` — `IObjectType.Id` этого слоя, в примере стоит 0 как заполнитель. Дальнейшие команды берут `typeId` отсюда или из `zulu_list_objects`, а не из шаблонной таблицы раздела 3. `objectCount` — `IElements.Count` теплослоя. Если карты нет, `isError` и фраза из раздела 9, без пустого успешного JSON.

### `zulu_list_objects`

```json
{ "typeId": 3 }
```

`typeId` можно не передать. Тогда в списке все объекты слоя. Если передан — это `id` из `zulu_status.types` открытой карты. Число в примере условное.

Элемент списка:

```json
{
  "sys": 12,
  "typeId": 3,
  "typeName": "Потребитель",
  "modeId": 1,
  "modeName": "Работа",
  "graph": "symbol",
  "name": "ул. …"
}
```

`name` берётся из поля `Name`, если строка семантики есть. Нет строки — поле опускается, объект в список всё равно входит. Для участка дополнительно `fromSys` и `toSys` из `INetworkObject.KeyBegin` и `KeyEnd`.

Обход:

```csharp
var list = new List<object>();
var keys = layer.ElementKeys;
for (int i = 1; i <= keys.Count; i++)
{
    var element = layer.Elements.GetElement(keys.Item(i));
    if (typeFilter == null || element.TypeID == typeFilter)
        list.Add(Brief(layer, element));
}
```

`ElementKeys.Item` по руководству нумеруется с 1, ключ передаётся в `Elements.Item`. Число элементов списка сверяется с `Count`.

### `zulu_get_object`

```json
{ "sys": 12 }
```

Ответ:

```json
{
  "sys": 12,
  "typeId": 2,
  "typeName": "Узел",
  "modeId": 1,
  "modeName": "Тепловая камера",
  "graph": "symbol",
  "x": 0.0,
  "y": 0.0,
  "fields": [
    {
      "name": "Name",
      "title": "Наименование узла",
      "value": "ТК-1",
      "display": "ТК-1",
      "writable": true
    }
  ]
}
```

Для участка вместо `x`/`y` — `points: [{x, y}, …]`, `fromSys`, `toSys`. Точки из `element.PolyLine`: `GetX`/`GetY` с 1 до `NumTops`, в этом порядке. Свойство возвращает копию вершин.

`graph` для символа — `symbol`, для ломаной — `polyline`. Иной `GraphType` отдаётся числом и запись полей для него в первой версии закрыта той же фразой, что и для неизвестного типа.

Инцидентные объекты в карточку кладём массивом `incident: [{sys, typeId, relation}]`, где `relation` это `in` или `out` по двум вызовам `GetIncidentElements` (`eIncidentIncoming`, `eIncidentOutcoming`). Это нужно врезке и удалению, чтобы видеть, чем узел связан, до того как его двигать.

## 14. Общие правила геометрии

Любая изменяющая команда:

1. `HeatLayer.Require`.
2. Проверить аргументы и существование ссылок (`fromSys`, `toSys`, `sectionSys`) **до** `StartEdit`.
3. `map.Layers.EditLayer = layer`.
4. Запомнить `layer.Elements.Count` и ключ, который команда имеет право уничтожить.
5. `StartEdit`. Успех — число больше нуля; первый захват по руководству возвращает 1, и `EditState` становится 1. Ноль — слой занят, `StopEdit` не вызывается, наружу ошибка `слой не захвачен`. Серверный слой метод не редактирует: команда возвращает `серверный слой этой версией не редактируется` и на этом заканчивается. Признак серверного слоя читается у объекта слоя на шаге 2 и записывается в журнал. `StopEdit` вызывается один раз на один успешный `StartEdit`.
6. Сделать операцию.
7. `StopEdit`.
8. Если на любом шаге после `StartEdit` выброшено исключение — `map.Undo()` один раз и проверить, что исходный ключ на месте и `Count` вернулся. Если не вернулся, в канал пишется `Undo не собрал слой`, наружу — `isError` с этой фразой. Второе `Undo` само не вызываем: откатывать чужую правку пользователя нельзя.
9. `Save` и `SaveAs` не вызывать ни у карты, ни у документа.

Ответ геометрической команды всегда содержит новый или затронутый `sys` и поле `how` со значением `api` (метод слоя из руководства) или `composed` (собрали из нескольких методов, потому что штатный на этой копии не собрал сеть). Штатный путь вызывается первым. Составной описан ниже и включается только тем отказом, который шаг 4 увидел на копии.

Координаты новых точек проверяются так: оба числа конечные, не `NaN`. Совпадение с существующим узлом ближе чем на допуск не лечим молча. Допуск на шаге 4 берётся из печати `GetXY` двух соседних камер: заведомо меньше самого короткого участка сети и больше нуля. До печати допуск в код не ставится, а `zulu_add_symbol` отказывается, если `GetClosestElementByXY(x, y, probe, …)` нашёл объект при `probe`, который на время отладки равен 0.01 в единицах `GetXY`. Если 0.01 окажется слишком грубым или слишком мелким, его заменяет число из журнала шага 4.

`ElemStyle` для `AddPolyLine` берётся у режима типа «Участки»: `mode.ElemStyle`. Передавать пустой стиль нельзя — аргумент в сигнатуре обязательный.

## 15. Участок между двумя узлами

`zulu_add_section`:

```json
{
  "fromSys": 4,
  "toSys": 9,
  "mode": "Включен",
  "fields": { "Dpod": 0.1, "Dobr": 0.1, "Ke_pod": 0.5, "Ke_obr": 0.5, "Kz_pod": 1.0, "Kz_obr": 1.0 }
}
```

`mode` можно не передавать, тогда ищется режим `Включен` у типа «Участки». `fields` можно не передавать, тогда у нового участка остаётся пустая запись, как `add_blank`. Если `fields` есть, они проходят `FieldPolicy` для имени «Участки». `L` в этой пачке можно передать, и тогда оно пишется как исходное. Нет `L` — поле не заполняется длиной отрезка.

Оба конца — уже существующие объекты слоя с графикой символа (`eGraphTypeTypedSymbol`). Участок между «воздухом» и точкой, которой нет на слое, не создаётся. `fromSys` и `toSys` различны.

Порядок `api`:

```csharp
public int AddSection(HeatLayer heat, int fromSys, int toSys, IObjectMode mode)
{
    var layer = heat.Layer;
    var a = layer.Elements.GetElement(fromSys);
    var b = layer.Elements.GetElement(toSys);
    a.GetXY(out double x1, out double y1);
    b.GetXY(out double x2, out double y2);

    var line = new PolyLine();
    line.AddPoint(x1, y1);
    line.AddPoint(x2, y2);

    int sys = layer.AddPolyLine(line, mode.ElemStyle, heat.Id("Участки"), mode.Id);
    if (sys < 0)
        throw new ToolError(layer.GetLastErrorString());

    var bound = layer.NetworkObjects[eNetworkObjectFilter.eNetworkArcs].GetItemByKey(sys);
    if (bound == null || bound.KeyBegin != fromSys || bound.KeyEnd != toSys)
        throw new ToolError($"Участок {sys} создан, концы к узлам не привязались.");

    return sys;
}
```

Руководство говорит, что обычная запись линии соединяет её с узлами сети так же, как линия, добавленная в буфере и затем завершённая. Вершины здесь — точки уже стоящих узлов, поэтому концы читаются сразу через `GetItemByKey`. `UpdateElem` не вызывается. `AttachToNodes` тоже не вызывается: он двигает концы выделенных линий в окрестности, заданной в метрах, и затронул бы чужое выделение.

Если `AddPolyLine` вернул −1 или концы не совпали, `Undo` возвращает слой и наружу идёт ошибка. Второго способа привязать концы в этой версии нет.

Ответ:

```json
{ "sys": 40, "fromSys": 4, "toSys": 9, "how": "api" }
```

После ответа, если были `fields`, та же команда вызывает `Semantics.Write` для нового `sys`. Запись полей после неудачной привязки не начинается: сначала `Undo`, потом ошибка.

## 16. Новый символ

`zulu_add_symbol`:

```json
{
  "typeId": 2,
  "x": 100.0,
  "y": 200.0,
  "mode": "Тепловая камера",
  "fields": { "Name": "ТК-новая", "H_geo": 142.5 }
}
```

`typeId` — ключ типа «Узел», «Потребитель» или «Задвижка» на открытом слое (тот, что вернул `zulu_status`). Число в примере — иллюстрация, не константа плагина. Источник этой командой не создаётся: первая версия источник не добавляет.

```csharp
public int AddSymbol(ILayer layer, int typeId, double x, double y, IObjectMode mode)
{
    int sys = layer.AddSymbol(x, y, typeId, mode.Id);
    if (sys < 0)
        throw new ToolError(layer.GetLastErrorString());

    var created = layer.Elements.GetElement(sys);
    created.GetXY(out double xr, out double yr);
    if (xr != x || yr != y)
        throw new ToolError($"Символ {sys} встал в ({xr}, {yr}), а не в ({x}, {y}).");

    return sys;
}
```

Сравнение координат — в тех же `double`, которые только что ушли в `AddSymbol`. Если Zulu округляет до своего шага плана, шаг 4 записывает допуск, и сравнение заменяется на него. До этого прогон на копии карты покажет, равны ли числа бит-в-бит.

`fields` пишутся после появления ключа, тем же `Semantics.Write`. Отказ записи откатывает и символ: `Undo`, затем проверка, что `sys` исчез.

Ответ: `{ "sys", "typeId", "modeId", "x", "y", "how": "api" }`.

## 17. Перенос узла

`zulu_move_node`:

```json
{ "sys": 8, "x": 110.0, "y": 210.0 }
```

Объект — символ (`eGraphTypeTypedSymbol`) типа «Узел», «Потребитель» или «Задвижка». Участок этой командой не двигается: его геометрия следует за узлами, если объектная модель сохраняет связь.

Сначала читаем инцидентные участки и их `KeyBegin`/`KeyEnd`.

Перенос — `Shift` с сохранением связи. Руководство задаёт `flags` 0 как обычный сдвиг, а `KeepLink` true — как сдвиг концов примыкающих участков.

```csharp
element.GetXY(out double x0, out double y0);
element.Shift(x - x0, y - y0, KeepLink: true, flags: 0);
element.GetXY(out double xr, out double yr);
```

После `Shift` каждый инцидентный участок обязан по-прежнему существовать и ссылаться на этот `sys` тем же концом, а соответствующая вершина ломаной — совпасть с новой точкой узла. Если связь порвалась, `Undo` и ошибка `перенос не утащил участки`. `MoveToXY` связь участков в руководстве не обещает, команда его не вызывает. `flags` 4 не передаём: в этом режиме аргументы становятся точкой центра, а не сдвигом.

Ответ: `{ "sys", "x", "y", "how": "api" }`.

## 18. Врезка узла в участок

`zulu_insert_node`:

```json
{
  "sectionSys": 15,
  "x": 120.0,
  "y": 180.0,
  "typeId": 2,
  "mode": "Тепловая камера",
  "fields": { "Name": "ТК-врезка" }
}
```

`sectionSys` — существующий участок (тип «Участки», ломаная). `typeId` — «Узел», «Потребитель» или «Задвижка» на открытом слое. Точка лежит на ломаной: доля вдоль полилинии считается в плане по вершинам `PolyLine`. Порог расстояния до ближайшего сегмента — тот же допуск, что в разделе 14. Точка вне линии — отказ `точка не на участке`, слой не меняется.

Штатный путь — `InsertSymbol`, в руководстве он так и описан: разбивает участок символом.

```csharp
int symbolSys = layer.InsertSymbol(
    elemId: sectionSys,
    num: segmentIndex,
    insType: 0,
    x: x,
    y: y,
    typeId: typeId,
    modeNum: mode.Id);
```

`segmentIndex` — номер отрезка с нуля. Вершины ломаной при этом с 1, так что отрезок 0 лежит между вершинами 1 и 2. `insType` 0 режет этот отрезок в точке `(x, y)`. `insType` 1 режет вершину с номером `num` и в этой команде не используется. `mode.Id` больше нуля, поэтому метод создаёт новый символ и возвращает его id. Возврат −1 — отказ, слой откатывается `Undo`.

По руководству исходный участок сохраняет свой id, вторая половина получает новый, объектов становится на два больше: символ и новая половина. Второй id участка — тот новый ключ, который не равен возвращённому id символа; до и после вызова его видно по `GetLargestID` и по `ElementKeys`. Ответ `api`: `sys` — символ, `leftSys` или `rightSys` — прежний `sectionSys`, второй из них — новая половина, поля `removedSys` нет.

Шаг 4 на копии проверяет это описание и ещё то, чего в странице метода нет: связались ли `KeyBegin`/`KeyEnd` и разделилось ли хранимое `L` правилом `EditActions`. Если на копии метод не даёт двух участков с узлом между ними, рабочая команда переходит на составной путь.

Составной путь, если штатный метод на копии не собрал сеть. Всё ещё только объектная модель:

1. Прочитать у исходного участка `KeyBegin`, `KeyEnd`, ломаную, режим, белый список полей (значения).
2. `AddSymbol` в точке врезки.
3. Разрезать вершины на две ломаные: от начала до точки и от точки до конца. Точка входит в обе.
4. `AddPolyLine` дважды, тип «Участки», тот же режим, стиль режима. Вершины концов — точки существующих узлов, чтобы обычная запись сама связала сеть.
5. Проверить оба `GetItemByKey`: левый участок `(KeyBegin, newSymbol)`, правый `(newSymbol, KeyEnd)`. Не сошлось — `Undo` и ошибка, исходный участок обязан остаться. `UpdateElem` не вызывается.
6. `DeleteElement(sectionSys)`.
7. Семантика новых участков: скопировать **только** белый список типа «Участки», кроме `L`. Значения те же, что были у исходного. Результаты (`G*`, напоры, `Time`, `Dist`, `Nist`, `Sist`) не копировать.
8. `L`: если у исходного участка длина была пустой, у обоих новых она пустая. Если число было, разделить его пропорционально длинам двух новых ломаных в координатах `GetXY` и записать два числа. Сумма равна старому `L`. Это повторяет правило `InsertSymbol` / `L = divide` из `EditActions` для случая, когда правило некому выполнить. Длину по вершинам не подставлять: хранимое `L` с длиной ломаной на плане может не совпадать.
9. Поля нового символа — из аргумента `fields`, через `FieldPolicy` типа символа.

Ответ составного пути:

```json
{
  "sys": 41,
  "leftSys": 42,
  "rightSys": 43,
  "removedSys": 15,
  "how": "composed"
}
```

Ответ штатного `InsertSymbol` — без `removedSys`, с прежним `sectionSys` в `leftSys` или `rightSys`. Ответ составного пути содержит `removedSys`, потому что исходный участок удалён и оба куска новые.

## 19. Удаление

`zulu_delete_object`:

```json
{ "sys": 41 }
```

Объект существует на слое. Команда удаляет тот `Sys`, который попросили, и не подчищает «хвосты» вокруг.

Для участка и для символа, который никуда не врезан (у инцидентных участков этот `sys` не стоит в `KeyBegin`/`KeyEnd` как развилка двух коллинеарных кусков), путь один:

```csharp
int code = layer.DeleteElement(sys);
var still = layer.Elements.GetElement(sys);
if (still != null)
    throw new ToolError(layer.GetLastErrorString());
```

Для символа, который сидит развилкой ровно двух участков (врезка), путь — `layer.ExcludeSymbol(sys)`. Руководство описывает это на группе через `Selection.ExcludeSymbols` и прямо говорит, что метод делает то же, что `Layer.ExcludeSymbol` для каждого символа: символ, соединяющий два участка, удаляется, участки объединяются в один объект. Шаг 4 проверяет его на узле, который только что врезали на копии, и отдельно смотрит поле `L`, потому что страница метода про длину молчит:

- символ исчез;
- вместо двух участков один;
- его концы — внешние концы бывшей пары;
- `L`, если оба числа были, равно сумме.

Если `ExcludeSymbol` этого не делает, составной путь:

1. Найти два инцидентных участка, убедиться, что общих узлов ровно один и это удаляемый символ.
2. Собрать одну ломаную: вершины первого до символа плюс вершины второго после символа, без дубля точки символа.
3. `AddPolyLine` типа «Участки». Концы ломаной — точки внешних узлов, чтобы запись сама связала сеть.
4. Проверить `GetItemByKey`: концы нового участка — внешние концы бывшей пары. Не сошлось — `Undo`.
5. Сложить хранимые `L`, если оба заданы, и записать сумму на новый участок. Остальной белый список скопировать с того участка, чей `Dpod` не пустой; если диаметры различаются — отказ `участки врезки разные, склейка не сделана`, `Undo`. Склеивать разные диаметры молча нельзя.
6. `DeleteElement` символа и обоих старых участков.

Объект другого типа, в том числе «Источник», удаляется только `DeleteElement` и только по явному `sys`. Составная склейка для него не запускается.

Ответ: `{ "sys", "how": "api" }` или `{ "sys", "mergedSys", "how": "composed" }`.

Откат прогона — эта же команда. Отдельной команды «undo» в MCP нет: человек может нажать откат в Zulu, плагин для прогона удаляет то, что сам создал.

## 20. Схемы аргументов для `tools/list`

Описания команд пишутся по-русски и содержат единицы: диаметры в метрах, шероховатость в миллиметрах, координаты в системе `GetXY`. Иначе модель пришлёт 100 вместо 0.1.

Фрагмент регистрации:

```csharp
registry.Add(new Tool(
    name: "zulu_set_fields",
    description: "Записать исходные поля одного объекта открытого теплового слоя по Sys. " +
                 "Диаметры Dpod и Dobr — внутренние, в метрах (0.1, не 100). " +
                 "Шероховатость Ke_* — в миллиметрах. " +
                 "N_schem — целочисленный ключ справочника, не подпись. " +
                 "Результаты расчёта команда не принимает.",
    schema: """
    {
      "type": "object",
      "properties": {
        "sys": { "type": "integer" },
        "fields": { "type": "object", "additionalProperties": true }
      },
      "required": ["sys", "fields"],
      "additionalProperties": false
    }
    """));
```

Такие же схемы у остальных команд. `additionalProperties: false` у всех, кроме словаря `fields`, где имена проверяет `FieldPolicy`, а не JSON Schema: набор полей зависит от типа объекта, который схема не знает.

Имена команд стабильные. Переименовывать их после того, как Cursor начал звать, — ломать агента. Новая команда добавляется новым именем.

## 21. Прогон на открытой тепловой сети

Последний шаг плана, когда шаги 1–5 уже зелёные. В Zulu открыта какая угодно карта с тепловым слоем. Плагин не выбирает её по имени. Zulu карту сам не сохраняет, пока человек не нажмёт сохранение. Перед прогоном копия каталога этого слоя лежит рядом, чтобы было откуда вернуть файлы, если `Undo` и удаление не соберут документ. Плагин эту копию не трогает и путь к ней не знает.

Сценарий одного прохода, все вызовы через MCP:

1. `zulu_status` — в ответе имя открытой карты, имя теплового слоя и фактические `id` пяти типов.
2. `zulu_list_objects` с `typeId` типа «Узел» из ответа шага 1 — есть камеры, у одной берём `sys`.
3. `zulu_get_object` по этой камере — есть `Name`, `H_geo`, координаты.
4. `zulu_get_object` по участку, у которого эта камера в `fromSys` или `toSys`.
5. `zulu_set_fields` на участке: одно исходное поле, которое в карточке пустое или заранее записанное в журнал (например `Ke_pod`). Ответ `written: 1`, повторное чтение показывает то же число.
6. Врезка узла типа 2 в этот участок, в точку на его ломаной.
7. `zulu_get_object` нового узла и обоих кусков: концы сходятся на новом `sys`.
8. `zulu_delete_object` нового узла. Снова один участок между прежними концами, либо — если штатное удаление так не умеет и сработал составной путь — `mergedSys` с теми же внешними концами.
9. Вернуть `Ke_pod` к значению из шага 4 отдельным `zulu_set_fields`, если прогон его менял и старое значение нужно сохранить.

На время прогона расчёт ZuluThermo не запускать: нам нечего сравнивать в результатах, и легко принять затёртый результат за ошибку записи.

## 22. Риски, которые остаются в коде

Аргументы врезки и переноса руководство задаёт. На копии карты остаётся проверить то, чего страницы методов не говорят: связал ли `AddPolyLine` концы с узлами, разделил ли `InsertSymbol` хранимое `L`, суммировал ли `ExcludeSymbol` две длины. Если штатный вызов на копии не собирает сеть, команда идёт составным путём из разделов 15 и 18. Прямой записи в `.b01` нет ни в одном из путей.

Второй риск — `autorun`. Если эта сборка Zulu не загружает модуль при старте, порт откроет пункт меню: `ConnectZuluPlugin` всё равно вызывает `Lock()`, и слушатель живёт до выхода. Строка в журнале показывает, слушает ли порт сразу после запуска.

Третий риск — `HttpListener` без резервации URL. `netsh http add urlacl` из раздела 6 делается один раз для пользователя, под которым запускают Zulu. Ошибка `Access denied` на `Start()` пишется в канал вывода целиком, вместе с командой `netsh`, которую осталось выполнить.

## 23. Чеклист

Отмечать по порядку. Пункт не отмечается, пока проверка из него не выполнена на запущенном Zulu, а не только сборкой.

### Шаг 1. Пустой плагин

- [x] `dotnet build -c Release` даёт `ZuluMcp.dll` и `ZuluMcp.comhost.dll`, платформа x64.
- [x] comhost зарегистрирован `regsvr32`, DLL лежит в каталоге `Zulu.exe`.
- [x] `ZuluMcp.plugin` лежит в `Plug-Ins\ZuluMcp`, чужие `.plugin` не изменены.
- [x] После перезапуска Zulu в меню есть «Zulu MCP», и без щелчка по нему в выводе уже есть `ZuluMcp слушает http://127.0.0.1:8765/mcp`.
- [ ] Повторный `Ping` не занимает порт второй раз и возвращает успех.
- [x] `IZulu` получен из аргумента `ConnectZuluPlugin`, `GetActiveObject` в коде нет.
- [x] `Lock()` вызван из `ConnectZuluPlugin`, порт жив до выхода из Zulu.
- [x] Выход из Zulu вызывает `DisconnectZuluPlugin` и отпускает порт (повторный запуск Zulu снова садится на 8765).

### Шаг 2. HTTP и статус

- [x] Выполнен `netsh http add urlacl` для `http://127.0.0.1:8765/` и пользователя Zulu.
- [x] `initialize` с `2025-03-26` и с `2025-06-18` возвращает ту же `protocolVersion` и `Mcp-Session-Id`.
- [x] `notifications/initialized` отвечает 202 без тела.
- [x] `tools/list` содержит ровно девять имён из раздела 1. Команды геометрии можно временно не регистрировать, пока не закрыт шаг 4, но имена и схемы у них уже те, что в этом файле.
- [x] `zulu_status` без Zulu-карты возвращает `isError`, тело слоя не меняется.
- [x] `zulu_status` на открытой карте возвращает её имя и тепловой слой. В `types` есть «Источник», «Узел», «Потребитель», «Задвижка», «Участки», а `id` у них — те, что у этого слоя, не константы из раздела 3.
- [x] В журнал напечатаны `Id` и `Name` режимов этих пяти типов. `Modes.Item` с 1 и по имени возвращает тот же режим, `Id` совпадает с номером для `AddSymbol`.
- [x] В журнал записано, локальный слой или серверный. Для серверного команды записи заранее возвращают отказ.
- [x] Запрос с чужим `Origin` отвергнут.
- [x] Слушатель не отвечает на адресе машины в локальной сети, только на `127.0.0.1`.

### Шаг 3. Список, карточка, запись

- [x] `zulu_list_objects` обходит `ElementKeys` с 1 до `Count` и возвращает столько же объектов.
- [x] У участка в списке есть `fromSys` и `toSys`, они находятся отдельной карточкой как узлы.
- [x] `zulu_get_object` по камере отдаёт `Name`, `H_geo`, `x`, `y` и помечает `writable` только у полей из белого списка.
- [x] `zulu_get_object` по потребителю отдаёт `N_schem` числом в `value` и подписью в `display`.
- [x] Запись `Ke_pod = 0.5` на одном участке возвращает `written: 1`, повторное чтение даёт 0.5.
- [x] Запись `Dpod = 100` отвергнута, значение в карточке прежнее.
- [x] Запись `Dpod = 0.1` проходит.
- [x] Запись `H_pod`, `Gpod`, `T1_t`, `Nist`, `Time` отвергнута, в объектной модели те же числа, что до вызова.
- [x] Запись `H_ras` на источнике проходит, запись `H_ras` на камере отвергнута.
- [x] Пачка из разрешённого и запрещённого поля не меняет ни одного поля.
- [x] `N_schem` строкой-подписью отвергнут, целым ключом принят.
- [x] Несуществующий `Sys` не создаёт строку семантики.
- [x] Объект без семантической строки даёт карточку с `semantics: null` и отказ записи.

### Шаг 4. Проба врезки и привязки на копии карты

- [x] Открыта копия карты. Единственный рабочий файл карты для пробы не открыт.
- [x] В журнал записаны `GetXY` известной камеры и самый короткий участок в единицах слоя. Допуск соседства выбран и записан в `Geometry`.
- [x] `AddPolyLine` между двумя узлами копии возвращает id больше нуля. `GetItemByKey` показывает `KeyBegin` и `KeyEnd` этих узлов. `UpdateElem` не вызывался.
- [ ] Если концы не связались, это записано, и `zulu_add_section` на таком отказе делает `Undo` и возвращает ошибку.
- [x] `InsertSymbol` с `insType` 0 и номером отрезка с нуля возвращает id символа. Прежний id участка остаётся у одной половины, вторая половина — новый ключ. В журнале `KeyBegin`, `KeyEnd` и `L`.
- [x] Либо этот вызов остаётся рабочим путём, либо на копии он не собрал сеть и дальше идёт составной путь раздела 18.
- [x] Составной путь, если он остаётся, делит хранимое `L` и не подставляет длину по вершинам. Результаты расчёта на новые участки не скопированы.
- [x] `Shift(..., KeepLink: true, flags: 0)` на копии двигает узел, инцидентные участки держат тот же `sys`. `MoveToXY` не вызывался.
- [x] `ExcludeSymbol` на врезанном узле склеивает участок. Если оба `L` были числами, сумма записана в журнал: сошлась она или нет.
- [ ] `StartEdit` на локальной копии возвращает 1, `EditState` становится 1, один `StopEdit` отпускает слой.
- [x] После неудачной пробы `Undo` вернул число объектов. Копия карты не сохранялась плагином.

### Шаг 5. Остальные геометрические команды

- [x] `zulu_add_section` на копии между двумя узлами, карточки концов сходятся, `how` заполнен.
- [x] Без `fields` длина `L` пустая, если Zulu сам её не проставил правилом слоя. Если проставил — в журнале отмечено, и это поведение `api`, не доработка плагина.
- [x] `zulu_add_symbol` для типов «Узел», «Потребитель» и «Задвижка», с `typeId` из `zulu_status` этой карты. «Источник» и «Участки» этой командой отвергнуты.
- [x] `zulu_move_node` двигает камеру, участки остаются привязаны, координата в карточке новая.
- [x] `zulu_insert_node` возвращает ключи, которые читаются обратно `zulu_get_object`.
- [x] `zulu_delete_object` убирает созданный символ. Повторная карточка — `нет объекта`.
- [x] Ни одна команда не вызывает `Save`.
- [ ] В каталоге слоя за время шага 5 не менялись `sqlite` и `b01` (их пишет только человек сохранением). Это проверяется временем файлов до и после, при несохранённом документе.

### Шаг 6. Прогон на открытой тепловой сети

- [ ] Рядом лежит копия каталога открытого слоя, сделанная при закрытом Zulu. Плагин этот путь не содержит.
- [ ] Пройден сценарий раздела 21 на той карте, которая открыта. Имя карты в плагине не зашито.
- [ ] После отката врезки концы участка те же, что до врезки.
- [ ] Поле, тронутое в сценарии, возвращено к прежнему значению.
- [ ] Расчёт ZuluThermo этим прогоном не запускался.
- [ ] Человек сохраняет карту сам, когда картинка в окне Zulu его устраивает.

### Шаг 7. Текст окна «Сообщения». Отложен

Не начинать, пока не закрыты шаги 1–6. Числа расчёта сюда не входят: их читает карточка объекта из полей слоя. Этот шаг — протокол и ошибки, которые Zulu печатает только во вкладку.

В руководстве у `IOutputChannel` нет чтения уже выведенных строк. В сборке `Zulu.Interop.Zulu` есть `SaveToFile(FilePath, Flags)` и `SaveToHtml(HtmlPath, Flags)`. Страницы этих методов в руководстве нет, смысл `Flags` не описан. Пока флаг не известен, методы не вызывать.

- [ ] Известен смысл `Flags` у `SaveToFile` или `SaveToHtml`, либо на открытом Zulu проверен вызов с явным флагом и временным файлом. Файл после чтения удаляется. Каталог слоя и карта этим файлом не становятся.
- [ ] Команда MCP возвращает текст вкладки: и строки плагина, и то, что напечатал сам Zulu, в том числе ошибку расчёта.
- [ ] Числа расчёта по-прежнему берутся из полей объекта, а не из разобранного текста окна.
- [ ] Команда не запускает расчёт ZuluThermo и не вызывает `Save` карты.

### Сквозные запреты (проверяются вместе с шагом 3 и шагом 5)

- [x] В проекте нет ссылки на `System.Data.SQLite` и нет зашитого пути к файлам слоя (`*.sqlite`, `*.b01`) и к карте.
- [x] Нет команды и нет кода запуска решателя ZuluThermo.
- [x] Нет прослушивания нелокального адреса и нет токена, который можно забыть выключить.
- [x] Нет второго транспорта stdio.
- [x] Колонки семантических таблиц кодом не добавляются и не переименовываются.
