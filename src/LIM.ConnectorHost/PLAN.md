> Исторический план первоначальной реализации. Текущее поведение, общие контракты,
> долговечный журнал и ограничения описаны в [README.md](README.md).
> Отметки ниже не являются проверкой текущей версии.

# План реализации LIM.ConnectorHost

## Предварительный анализ

**Что уже есть:**
- `LIM.Connector` — готовая библиотека для подключения к приборам (TCP, ASTM/HL7)
- `LIM.SharedKernel` — контракты, сообщения, Rebus/RabbitMQ инфраструктура
- `LIM.LisAdapter` — Outbox/Inbox паттерн, очереди RabbitMQ (`lim.connector-host` уже определена)
- `LIM.WebApi` + `LIM.ApplicationCore` — модель `ConsumerInstrument` (Guid), `Instrument` (int)

**Что нужно создать:**
- Проект `LIM.ConnectorHost` — фоновое приложение (.NET 8, `OutputType=Exe`)
- Контракты конфигураций и состояний в `LIM.SharedKernel`
- Управление жизненным циклом коннекторов, обмен через RabbitMQ, кэш Redis, локальное хранилище

---

## Этап 0: Контракты в LIM.SharedKernel ✅ ВЫПОЛНЕН

Добавлены в репозиторий:

### Enums
| Файл | Описание |
|------|----------|
| `Enums/ConnectorState.cs` | Состояния коннектора: Created, Running, Stopping, Stopped, Failed, Restarting |
| `Enums/TransportMode.cs` | Роль в TCP: Server, Client |
| `Enums/InstrumentProfile.cs` | Профили приборов: DefaultAstm, Saphir400, Miura, AU480, Metascan, DefaultHl7, MedicalSystem, ThermoFisherScentific |

### Contracts
| Файл | Описание |
|------|----------|
| `Contracts/IConnectorConfiguration.cs` | Конфигурация коннектора (ConsumerInstrumentId, Profile, TransportMode, HostAddress, Port...) |
| `Contracts/IHostStatus.cs` | Состояние хоста (HostId, ConnectedAt, Instruments) |
| `Contracts/InstrumentStatus.cs` | Состояние прибора (ConsumerInstrumentId, State, LastError, LastHeartbeat) |

### Messages (Rebus)
| Файл | Описание |
|------|----------|
| `Messages/ApplyConnectorConfiguration.cs` | Команда от менеджмента на применение конфигурации |
| `Messages/RemoveInstrument.cs` | Команда на удаление коннектора |
| `Messages/RestartInstrument.cs` | Команда на перезапуск коннектора |
| `Messages/HostHeartbeat.cs` | Периодический heartbeat хоста |
| `Messages/HostStatusReport.cs` | Отчёт состояния хоста и приборов |
| `Messages/InstrumentStateChanged.cs` | Событие изменения состояния прибора |

### DTO-сериализации
| Файл | Описание |
|------|----------|
| `Messages/ConnectorConfigurationData.cs` | Реализация IConnectorConfiguration |
| `Messages/HostStatusData.cs` | Реализации IHostStatus + InstrumentStatus |

Сборка решения проходит успешно (0 ошибок).

### 0.1. Контракт конфигурации коннектора

```csharp
// Contracts/IConnectorConfiguration.cs
public interface IConnectorConfiguration
{
    Guid ConsumerInstrumentId { get; }
    InstrumentProfile Profile { get; }       // из LIM.Connector
    string SystemName { get; }
    string AnalyzerName { get; }
    TransportMode TransportMode { get; }
    string HostAddress { get; }
    int Port { get; }
    TimeSpan ExportInterval { get; }
    AstmCompatibilityOptions? Compatibility { get; }
}
```

Реализация — `ConnectorConfigurationData` (sealed record), маппинг из `ConsumerInstrument` (из ApplicationCore).

### 0.2. Контракт состояния хоста

```csharp
// Contracts/IHostStatus.cs
public interface IHostStatus
{
    string HostId { get; }
    DateTime ConnectedAt { get; }
    IReadOnlyList<InstrumentStatus> Instruments { get; }
}

// Contracts/InstrumentStatus.cs
public interface InstrumentStatus
{
    Guid ConsumerInstrumentId { get; }
    ConnectorState State { get; }
    string? LastError { get; }
    DateTime? LastHeartbeat { get; }
}

public enum ConnectorState { Created, Running, Stopping, Stopped, Failed, Restarting }
```

### 0.3. Команды и события Rebus

```csharp
// Messages/ApplyConnectorConfiguration.cs  — команда от менеджмента
// Messages/RemoveInstrument.cs             — команда на удаление коннектора
// Messages/RestartInstrument.cs            — команда на перезапуск коннектора
// Messages/HostHeartbeat.cs                  — heartbeat хоста
// Messages/HostStatusReport.cs               — отчёт состояния
// Messages/InstrumentStateChanged.cs         — изменение состояния прибора
```

### 0.4. Контракты команд с idempotency

```csharp
// Messages/ApplyConnectorConfiguration.cs
public interface IApplyConnectorConfiguration
{
    Guid ConsumerInstrumentId { get; }
    InstrumentProfile Profile { get; }
    string SystemName { get; }
    string AnalyzerName { get; }
    TransportMode TransportMode { get; }
    string HostAddress { get; }
    int Port { get; }
    TimeSpan ExportInterval { get; }
    AstmCompatibilityOptions? Compatibility { get; }
    string IdempotencyKey { get; }  // UUID, для защиты от дубликатов
}

// Messages/RemoveInstrument.cs
public interface IRemoveInstrument
{
    Guid ConsumerInstrumentId { get; }
    string IdempotencyKey { get; }
}

// Messages/RestartInstrument.cs
public interface IRestartInstrument
{
    Guid ConsumerInstrumentId { get; }
    string IdempotencyKey { get; }
}
```

### 0.5. Существующий контракт

```csharp
// Messages/OrderChanged.cs — уже есть, хост будет подписан на эту очередь
```

---

## Этап 1: Структура проекта

```
src/LIM.ConnectorHost/
├── LIM.ConnectorHost.csproj
├── Program.cs
├── appsettings.json
├── appsettings.Development.json
├── README.md
│
├── Configuration/
│   ├── ConnectorHostOptions.cs          # Основные настройки хоста
│   └── ConnectorConfigurationMapper.cs  # ConsumerConfiguration → ConnectorOptions
│
├── Connectors/
│   ├── IConnectorManager.cs             # Интерфейс управления
│   ├── ConnectorManager.cs              # Реализация — оркестратор
│   ├── ConnectorInstance.cs             # Обёртка над Connector с состоянием
│   └── ConnectorFactory.cs              # Создание Connector из опций
│
├── Data/
│   └── InstrumentDataService.cs         # IInstrumentDataService для коннектора
│
├── Messaging/
│   ├── OrderChangedHandler.cs           # IHandleMessages<OrderChanged>
│   ├── HostStatusPublisher.cs           # Публикация статусов в RabbitMQ
│   └── ResultForwarder.cs               # Перенаправление результатов в LIS
│
├── Persistence/
│   └── LocalConfigStore.cs              # JSON-файл для офлайн-запуска
│
├── Health/
│   ├── HeartbeatService.cs              # Периодический heartbeat
│   └── StatusReportingService.cs        # Отчёт состояния в менеджмент
│
└── Extensions/
    └── ServiceCollectionExtensions.cs   # Регистрация всех сервисов
```

---



### Idempotency

Двухуровневая защита:

**Уровень 1 — Adapter (кэш ответов):**
- `idempotencyKey` → сохранённый HTTP-ответ в Redis (TTL 24ч)
- Повторный запрос с тем же ключом → возвращает кэшированный ответ

**Уровень 2 — ConnectorHost (защита от дубликатов):**
- Команда Rebus содержит `idempotencyKey`
- ConnectorHost проверяет Redis: `processed:{key}` (TTL 1ч)
- Если уже обработано → игнорирует

### Idempotency по командам

| Команда | Ключ idempotency | Поведение при дубликате |
|---------|------------------|------------------------|
| `ApplyConnectorConfiguration` | `consumerInstrumentId` + `configHash` | Тот же конфиг → no-op. Другой → применить новый |
| `RemoveInstrument` | `consumerInstrumentId` | Уже удалён → no-op |
| `RestartInstrument` | `consumerInstrumentId` + window (5 сек) | Перезапуск в окне → no-op |

### Зависимости проекта

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>Exe</OutputType>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\LIM.SharedKernel\LIM.SharedKernel.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.AspNetCore.OpenApi" Version="8.0.10" />
    <PackageReference Include="Microsoft.Extensions.Hosting" Version="8.0.1" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Binder" Version="8.0.2" />
    <PackageReference Include="Polly" Version="8.5.0" />
    <PackageReference Include="StackExchange.Redis" Version="2.8.24" />
    <PackageReference Include="Rebus" Version="8.7.1" />
    <PackageReference Include="Rebus.RabbitMq" Version="8.3.0" />
    <PackageReference Include="Serilog.Extensions.Hosting" Version="8.0.0" />
    <PackageReference Include="Serilog.Sinks.Console" Version="6.0.0" />
    <PackageReference Include="Serilog.Sinks.File" Version="6.0.0" />
  </ItemGroup>
</Project>
```

---

## Этап 2: Зависимости проекта LIM.ConnectorHost

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>Exe</OutputType>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\LIM.Connector\LIM.Connector.csproj" />
    <ProjectReference Include="..\LIM.SharedKernel\LIM.SharedKernel.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Hosting" Version="8.0.1" />
    <PackageReference Include="Microsoft.Extensions.Hosting.Abstractions" Version="8.0.1" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Binder" Version="8.0.2" />
    <PackageReference Include="Polly" Version="8.5.0" />
    <PackageReference Include="StackExchange.Redis" Version="2.8.24" />
    <PackageReference Include="Serilog.Extensions.Hosting" Version="8.0.0" />
    <PackageReference Include="Serilog.Sinks.Console" Version="6.0.0" />
    <PackageReference Include="Serilog.Sinks.File" Version="6.0.0" />
  </ItemGroup>
</Project>
```

---

## Этап 3: Детали реализации

### 3.1. Точка входа (`Program.cs`)

```csharp
var builder = Host.CreateApplicationBuilder(args);

// Конфигурация
builder.Services.Configure<ConnectorHostOptions>(
    builder.Configuration.GetSection("ConnectorHost"));

// LIM.Connector
builder.Services.AddLimConnectorDefaults();

// Rebus — подписка на OrderChanged, публикация результатов
builder.Services.AddRebus(config =>
    config.Receive("lim.connector-host")
         .Send("lim.lis-adapter")
         .UseRabbitMq(...)
         .SetMaxRetries(5));

// Redis
builder.Services.AddStackExchangeRedisCache(...);

// Локальное хранилище
builder.Services.AddSingleton<LocalConfigStore>();

// Сервисы хоста
builder.Services.AddSingleton<IConnectorManager, ConnectorManager>();
builder.Services.AddHostedService<ConnectorHostService>();
builder.Services.AddHostedService<HeartbeatService>();
builder.Services.AddHostedService<StatusReportingService>();

// Логи
builder.Host.UseSerilog();

var host = builder.Build();
await host.RunAsync();
```

### 3.2. Конфигурация (`Configuration/ConnectorHostOptions.cs`)

```csharp
public class ConnectorHostOptions
{
    public string HostId { get; set; } = "";          // GUID, генерируется при первом запуске
    public string ConfigFile { get; set; } = "connector-host.json";
    public RabbitMQConnection RabbitMQ { get; set; } = new();
    public RedisOptions Redis { get; set; } = new();
    public ManagementOptions Management { get; set; } = new();
    public LoggingOptions Logging { get; set; } = new();
}

public class ManagementOptions
{
    public string BaseUrl { get; set; } = "";
    public int PollIntervalSeconds { get; set; } = 30;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
}
```

### 3.3. Управление коннекторами (`Connectors/`)

**ConnectorInstance** — обёртка с состоянием:

```csharp
public sealed class ConnectorInstance : IAsyncDisposable
{
    public Guid ConsumerInstrumentId { get; }
    public ConnectorState State { get; private set; }
    public Connector? Inner { get; private set; }
    public Exception? LastError { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime LastTransitionAt { get; }

    public async Task StartAsync(CancellationToken ct);
    public async Task StopAsync(StopReason reason, CancellationToken ct);
    private void TransitionTo(ConnectorState newState);
}
```

**ConnectorManager** — оркестратор:

```csharp
public sealed class ConnectorManager : IConnectorManager, IHostedService
{
    private readonly Dictionary<Guid, ConnectorInstance> _instances = new();
    private readonly object _lock = new();

    // IHostedService
    public async Task StartAsync(CancellationToken ct);
    public async Task StopAsync(CancellationToken ct);

    // Применение конфигурации от менеджмента
    public async Task ApplyConfigurationsAsync(IReadOnlyList<IConnectorConfiguration> configs);
    public async Task RemoveInstrumentAsync(Guid consumerInstrumentId);
    public async Task RestartInstrumentAsync(Guid consumerInstrumentId);
    public async Task ReplaceInstrumentAsync(Guid id, IConnectorConfiguration newConfig);

    // Состояние
    public IReadOnlyDictionary<Guid, ConnectorInstance> GetInstances();
    public IHostStatus GetHostStatus();
}
```

**Ключевая логика ApplyConfigurationsAsync:**
1. Получить текущие конфигурации из локального store (fallback)
2. Сравнить с новыми (по `ConsumerInstrumentId`)
3. Для удалённых — вызвать `RemoveInstrumentAsync`
4. Для новых — создать `ConnectorInstance`, запустить
5. Для изменённых — вызвать `ReplaceInstrumentAsync` (остановить → создать новый)
6. Сохранить в локальный store
7. Отправить статус-отчёт

**Политика перезапуска при сбое:**
- Экспоненциальная задержка: 1s → 2s → 4s → 8s → 16s → 30s (max)
- Использовать Polly `RetryAsync` с `WaitAndRetryAsync`
- Логировать каждый перезапуск

### 3.4. Данные для коннектора (`Data/InstrumentDataService.cs`)

Реализация `IInstrumentDataService` — ключевой мост между коннектором и шиной:

```csharp
public class InstrumentDataService : IInstrumentDataService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<InstrumentDataService> _logger;
    private readonly IBus _bus;
    private readonly string _hostId;

    // GetOrders — Redis hash: "orders:{ConsumerInstrumentId}", field = barcode
    // LinkOrder — помечает в Redis как "sent to instrument"
    // SaveCheckpoint — Redis hash: "checkpoints:{ConsumerInstrumentId}"
    // GetResultsForExport — Redis list: "results:{ConsumerInstrumentId}"
    // MarkExported — удаляет из Redis
    // SaveMessage — Redis list: "inbox:{ConsumerInstrumentId}"
    // SaveResult — Redis + публикация ReceivedTestResult в RabbitMQ
    // SaveQualityControl — Redis + публикация ReceivedQualityControlResult
}
```

**Важный момент:** `SaveResult` и `SaveQualityControl` должны быть атомарными по отношению к публикации в RabbitMQ. Поскольку `IInstrumentDataService` вызывается из коннектора синхронно, а публикация асинхронна, используем паттерн:
1. Сохранить в Redis (быстро)
2. Опубликовать в RabbitMQ (await, с retry через Polly)
3. Если публикация не удалась — записать в локальный журнал для повторной отправки

### 3.5. Обработка назначений (`Messaging/OrderChangedHandler.cs`)

```csharp
public class OrderChangedHandler : IHandleMessages<OrderChanged>
{
    private readonly IConnectorManager _manager;
    private readonly IConnectionMultiplexer _redis;

    public async Task Handle(OrderChanged message)
    {
        // 1. Валидация: SchemaVersion, SourceId, AllowedInstrumentIds
        // 2. Сохранить в Redis кэш
        // 3. Если прибор активен — коннектор сам запросит назначения при следующем цикле
        // 4. Обработка отмены (IsCancelled) — пометить в Redis как отменённое
    }
}
```

### 3.6. Обработка команд управления (`Messaging/ConnectorCommandHandler.cs`)

```csharp
public class ConnectorCommandHandler :
    IHandleMessages<ApplyConnectorConfiguration>,
    IHandleMessages<RemoveInstrument>,
    IHandleMessages<RestartInstrument>
{
    private readonly IConnectorManager _manager;
    private readonly IdempotencyChecker _idempotency;

    public async Task Handle(ApplyConnectorConfiguration msg)
    {
        if (!await _idempotency.TryAcceptAsync(msg.IdempotencyKey))
            return; // already processed

        await _manager.ApplyConfigurationsAsync(msg.Instruments);
    }

    public async Task Handle(RemoveInstrument msg)
    {
        if (!await _idempotency.TryAcceptAsync(msg.IdempotencyKey))
            return;

        await _manager.RemoveInstrumentAsync(msg.ConsumerInstrumentId);
    }

    public async Task Handle(RestartInstrument msg)
    {
        if (!await _idempotency.TryAcceptAsync(msg.IdempotencyKey))
            return;

        await _manager.RestartInstrumentAsync(msg.ConsumerInstrumentId);
    }
}

// IdempotencyChecker — защита от дубликатов через Redis
public class IdempotencyChecker
{
    private readonly IConnectionMultiplexer _redis;
    private readonly TimeSpan _window;

    public async Task<bool> TryAcceptAsync(string idempotencyKey)
    {
        // SET processed:{key} 1 NX EX window
        var result = await _redis.GetDatabase()
            .StringSetAsync(
                $"processed:{idempotencyKey}",
                "1",
                _window,
                When.NotExists);
        return (bool)result;
    }
}
```

### 3.7. Локальное хранилище (`Persistence/LocalConfigStore.cs`)

```csharp
public class LocalConfigStore
{
    private readonly string _filePath;
    private readonly object _lock = new();

    // При запуске: загрузить конфигурацию, восстановить коннекторы
    // При изменении: сериализовать в JSON, записать атомарно (write to temp + rename)
    // Формат: { "HostId": "...", "Instruments": [ {...} ] }
}
```

### 3.8. Здоровье (`Health/`)

**HeartbeatService** — `PeriodicBackgroundService`:
- Интервал: 15 секунд (настраивается)
- Отправляет `HostHeartbeat` в RabbitMQ или HTTP POST в менеджмент
- Содержит: `HostId`, `Timestamp`, `InstrumentCount`, `RunningCount`

**StatusReportingService** — `PeriodicBackgroundService`:
- Интервал: 30 секунд
- Агрегирует состояния из `ConnectorManager.GetHostStatus()`
- Отправляет `HostStatusReport` в RabbitMQ

---

## Этап 4: Интеграция с решением

Добавить в `LimsMain.sln`:

```
Project("{FAE04EC0-30F-11D3-BF4B-00C04F79EFBC}") = "LIM.ConnectorHost",
    "src\LIM.ConnectorHost\LIM.ConnectorHost.csproj",
    "{NEW-GUID-HERE}"
EndProject
Project("{FAE04EC0-30F-11D3-BF4B-00C04F79EFBC}") = "LIM.ConnectionManagerAdapter",
    "src\LIM.ConnectionManagerAdapter\LIM.ConnectionManagerAdapter.csproj",
    "{NEW-GUID-HERE}"
EndProject
```

Добавить в секцию `NestedProjects`:
```
{NEW-GUID-HERE} = {827E0CD3-B72D-47B6-A68D-7590B98EB39B}  // ConnectorHost
{NEW-GUID-HERE} = {827E0CD3-B72D-47B6-A68D-7590B98EB39B}  // ConnectionManagerAdapter
```

---

## Этап 5: Тестирование

**Unit-тесты** (`tests/LIM.ConnectorHost.Tests/`):
- `ConnectorManagerTests` — применение конфигураций, перезапуск при сбое
- `InstrumentDataServiceTests` — Redis операции, публикация результатов
- `LocalConfigStoreTests` — загрузка/сохранение, атомарность

**Unit-тесты** (`tests/LIM.ConnectionManagerAdapter.Tests/`):
- `IdempotencyServiceTests` — дублирование запросов, TTL
- `ConnectorsControllerTests` — валидация, idempotency key
- `CommandPublisherTests` — публикация в RabbitMQ

**Интеграционные тесты:**
- Полный цикл: LIS → Adapter → RabbitMQ → ConnectorHost → Connector → результат → RabbitMQ → Adapter
- Сбой коннектора и восстановление
- Оффлайн-запуск (менеджмент недоступен, коннекторы работают из локального store)
- Idempotency: повторный запрос с тем же ключом → одинаковый ответ

---

## Этап 6: Docker

`src/LIM.ConnectorHost/Dockerfile`:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY LimsMain.sln .
COPY src/LIM.ConnectorHost/LIM.ConnectorHost.csproj src/LIM.ConnectorHost/
COPY src/LIM.Connector/LIM.Connector.csproj src/LIM.Connector/
COPY src/LIM.SharedKernel/LIM.SharedKernel.csproj src/LIM.SharedKernel/
RUN dotnet restore
COPY . .
RUN dotnet publish src/LIM.ConnectorHost/LIM.ConnectorHost.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "LIM.ConnectorHost.dll"]
```

`src/LIM.ConnectionManagerAdapter/Dockerfile`:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY LimsMain.sln .
COPY src/LIM.ConnectionManagerAdapter/LIM.ConnectionManagerAdapter.csproj src/LIM.ConnectionManagerAdapter/
COPY src/LIM.SharedKernel/LIM.SharedKernel.csproj src/LIM.SharedKernel/
RUN dotnet restore
COPY . .
RUN dotnet publish src/LIM.ConnectionManagerAdapter/LIM.ConnectionManagerAdapter.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "LIM.ConnectionManagerAdapter.dll"]
```

---

## Сводная таблица объёмов

| Этап | Задача | Оценка |
|------|--------|--------|
| **0** | Контракты в SharedKernel | 2-3 часа |
| **0.1** | Новые контракты: RemoveInstrument, RestartInstrument, idempotencyKey | 1 час |
| **1** | Структура проекта LIM.ConnectorHost, csproj, Program.cs | 1 час |
| **1.1** | LIM.ConnectionManagerAdapter (DMZ, REST, idempotency) | 4-5 часов |
| **2** | ConnectorInstance + ConnectorManager | 3-4 часа |
| **3** | InstrumentDataService (Redis + RabbitMQ) | 3-4 часа |
| **4** | OrderChangedHandler + ConnectorCommandHandler + ResultForwarder | 3 часа |
| **5** | LocalConfigStore + Heartbeat + StatusReporting | 2-3 часа |
| **6** | Интеграция в solution, Dockerfile, appsettings | 1 час |
| **7** | Unit-тесты | 3-4 часа |
| **8** | Интеграционное тестирование | 2-3 часа |
| **Итого** | | **25-33 часа** |

---

## Открытые вопросы (требуют решения)

1. ~~**Связь с менеджментом** — polling HTTP или Rebus-команды?~~ ✅ **Решено: только Rebus**
2. **Топология RabbitMQ** — хост подписывается на `lim.connector-host` (уже есть в LisAdapter) и публикует в `lim.lis-adapter` (уже есть). Нужно согласовать имена очередей.
3. **Идентификатор хоста** — генерировать при первом запуске и хранить в JSON?
4. **Атомарность SaveResult + публикация** — если RabbitMQ недоступен, результат теряется? Нужно локальное retry-хранилище.
5. **Аутентификация ConnectionManagerAdapter** — API key, JWT, mTLS? (в DMZ это критично)
6. **TTL для idempotency** — 1 час для команд, 24 часа для кэша ответов в адаптере — нормально?
7. **Нужен ли correlation ID** для трассировки запроса от HTTP до Rebus-команды?

---

## Поток инициализации при запуске

```
1. Program.cs создаёт Host
2. ConnectorHostService.StartAsync():
   a. Подключиться к Redis
   b. Подключиться к RabbitMQ (Rebus)
   c. Загрузить локальную конфигурацию из JSON
   d. Для каждого прибора из локальной конфига:
      - Создать ConnectorOptions
      - Создать ConnectorInstance
      - Запустить RunAsync()
   e. Начать polling менеджмента (или ждать сообщений Rebus)
3. При получении конфигурации от менеджмента:
   a. Сравнить с текущей
   b. Если изменилась — применить (остановить старый → создать новый)
   c. Сохранить в локальный JSON
4. При остановке хоста:
   a. Остановить все коннекторы (drain)
   b. Отключиться от RabbitMQ
   c. Зафиксировать локальную конфигурацию
```

## Поток назначений

```
1. LIS → PUT /api/v1/orders/{id} → LIM.LisAdapter
2. LisAdapter сохраняет в PostgreSQL + OutboxMessage (транзакция)
3. OutboxSender публикует OrderChanged в RabbitMQ (lim.connector-host)
4. ConnectorHost (OrderChangedHandler) получает сообщение
5. Сохраняет в Redis кэш
6. Connector (через IInstrumentDataService.GetOrders) читает из Redis
7. Прибор запрашивает назначения → Connector отправляет в формате прибора
```

## Поток результатов

```
1. Прибор → Connector (ASTM/HL7)
2. Connector (через IInstrumentDataService) сохраняет результат в Redis
3. Публикует ReceivedTestResult в RabbitMQ (lim.lis-adapter)
4. LisAdapter получает через Rebus, сохраняет в PostgreSQL + Inbox
5. LIS забирает через GET /api/v1/received-results
6. LIS подтверждает через POST /api/v1/received-results/accept
```
