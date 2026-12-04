# ZuluMcp

Плагин ZuluGIS, который открывает тепловой слой активной карты по [MCP](https://modelcontextprotocol.io). Сервер живёт внутри процесса ZuluGIS и отвечает на `http://127.0.0.1:8765/mcp`. Какую карту править, выбирает человек в ZuluGIS. Пока ZuluGIS не запущена, порт закрыт.

Плагин не пишет в файлы слоя. Пока карта открыта, ZuluGIS держит её в памяти и при сохранении затирает чужие правки `sqlite` и `b01`. Команды идут в объектную модель открытого документа.

Подробный контракт команд — в [IMPLEMENTATION.md](IMPLEMENTATION.md).

## Требования

- Windows, 64-битная ZuluGIS (`C:\Program Files\ZuluGIS\Zulu.exe`)
- [.NET 8](https://dotnet.microsoft.com/download/dotnet/8.0)
- права администратора на установку: копирование в `Program Files`, `regsvr32` и резервирование URL

Сборка ссылается на `C:\Program Files\ZuluGIS\ReferenceAssemblies`.

## Сборка

Из корня этого репозитория:

```powershell
dotnet build .\ZuluMcp.csproj -c Release
```

В `bin\Release\net8.0-windows\` появляются `ZuluMcp.dll`, `ZuluMcp.deps.json`, `ZuluMcp.runtimeconfig.json` и `ZuluMcp.comhost.dll`.

## Установка

ZuluGIS на время копирования и регистрации должна быть закрыта. Команды выполняются от администратора из корня репозитория:

```powershell
$src = ".\bin\Release\net8.0-windows"
$zulu = "C:\Program Files\ZuluGIS"
Copy-Item "$src\ZuluMcp.dll","$src\ZuluMcp.deps.json","$src\ZuluMcp.runtimeconfig.json","$src\ZuluMcp.comhost.dll" $zulu
New-Item -ItemType Directory -Force "$zulu\Plug-Ins\ZuluMcp" | Out-Null
Copy-Item ".\Plugin\ZuluMcp.plugin" "$zulu\Plug-Ins\ZuluMcp\"
regsvr32 /s "$zulu\ZuluMcp.comhost.dll"
netsh http add urlacl url=http://127.0.0.1:8765/ user=$env:USERDOMAIN\$env:USERNAME
```

Регистрируется `ZuluMcp.comhost.dll` через `regsvr32`. После перезапуска ZuluGIS в задачах есть пункт «Zulu MCP», а в окне вывода без щелчка по нему появляется строка `ZuluMcp слушает http://127.0.0.1:8765/mcp`. Если пункта нет, в журнале Windows обычно видна ошибка загрузки comhost: другая разрядность или отсутствие среды .NET 8.

В Cursor сервер добавляется в пользовательский `mcp.json`:

```json
{
  "mcpServers": {
    "zulu": {
      "url": "http://127.0.0.1:8765/mcp"
    }
  }
}
```

В Claude Code та же точка пишется в `.mcp.json` проекта или в пользовательский конфиг. У записи есть поле `type`:

```json
{
  "mcpServers": {
    "zulu": {
      "type": "http",
      "url": "http://127.0.0.1:8765/mcp"
    }
  }
}
```

Из командной строки: `claude mcp add --transport http zulu http://127.0.0.1:8765/mcp`.

Claude Desktop читает `%APPDATA%\Claude\claude_desktop_config.json` и принимает там локальную команду. Запись с полем `url` приложение при запуске удаляет из файла. Мост к порту ZuluGIS делает `mcp-remote`, для него нужен Node.js:

```json
{
  "mcpServers": {
    "zulu": {
      "command": "npx",
      "args": ["-y", "mcp-remote", "http://127.0.0.1:8765/mcp", "--allow-http"]
    }
  }
}
```

После правки Claude Desktop закрывают полностью и открывают снова.

Слушатель ZuluMcp отдельно не запускается: он поднимается вместе с ZuluGIS и останавливается при выходе из неё.

## Функции

Тепловой слой находится по именам типов ZuluThermo на открытой карте. Координаты команд — те же числа, которые отдаёт `GetXY`: система координат слоя, не широта и не долгота.

| Команда | Назначение |
|---|---|
| `zulu_status` | Имя открытой карты, тепловой слой, ключи его типов, версия Zulu |
| `zulu_list_objects` | Объекты слоя: `Sys`, тип, режим, имя. `typeId` можно не передавать |
| `zulu_get_object` | Карточка одного объекта по `Sys` |
| `zulu_set_fields` | Запись исходных полей одного объекта |
| `zulu_add_section` | Участок между двумя уже стоящими узлами |
| `zulu_insert_node` | Врезка узла в существующий участок |
| `zulu_add_symbol` | Новая камера, потребитель или задвижка |
| `zulu_move_node` | Перенос узла, потребителя или задвижки |
| `zulu_delete_object` | Удаление объекта по `Sys` |

`zulu_add_symbol` создаёт узел, потребителя и задвижку. Источник и участок этой командой не создаются. Насосная станция, дросселирующий узел, ЦТП, перемычка и обобщённый потребитель в этой версии только читаются.

Запись принимает исходные данные. Результаты расчёта (`G*`, напоры, давления, температуры с суффиксом `_t`, шайбы «из наладки») команда не берёт.

Единицы в `fields`:

- `Dpod` и `Dobr` — внутренний диаметр в метрах (`0.1`, не `100`);
- `Ke_*` — шероховатость в миллиметрах;
- `N_schem` — целочисленный ключ справочника, не текст подписи.

Если режим не передан, для нового объекта берётся режим слоя: узел — «Тепловая камера», потребитель — «Работа», задвижка — «Открыта», участок — «Включен».

Расчёт ZuluThermo плагин не запускает. Карту сохраняет человек в ZuluGIS.

## Лицензия

Код распространяется по [MIT](LICENSE). Лицензия покрывает только ZuluMcp. Для работы нужна отдельно лицензированная ZuluGIS. Имена Zulu, ZuluGIS и ZuluThermo принадлежат ООО «Политерм».
