# LIM — Agent Guidelines

Laboratory Infrastructure Management. .NET 8 / ASP.NET Core 8.

## Solution structure

```
LimsMain.sln
├── src/
│   ├── LIM.SharedKernel/        — общие контракты, интерфейсы, сообщения, Rebus
│   ├── LIM.ApplicationCore/     — бизнес-логика: модели, DTO, сервисы, исключения
│   ├── LIM.Infrastructure/      — EF Core, репозиторий, Identity, Serilog
│   ├── LIM.WebApi/              — REST-контроллеры, фильтры, модели запросов
│   ├── LIM.Connector/           — протоколы (ASTM, HL7, MLLP), транспорт, обработчики
│   ├── LIM.LisAdapter/          — адаптер для ЛИС: REST API, Outbox/Inbox, Rebus
│   ├── LIM.ConnectionManagerAdapter/ — REST API в DMZ для управления коннекторами
│   └── LIM.ConnectorHost/       — фоновое приложение: управление жизненным циклом коннекторов
└── tests/
    ├── LIM.UnitTests/           — xUnit + Moq
    └── LIM.IntegrationTests/    — интеграционные тесты (в разработке)
```

Каждый проект — отдельный `.csproj` в `src/<ProjectName>/`. Тесты дублируют структуру исходников: `tests/LIM.UnitTests/Connector/`, `tests/LIM.UnitTests/Infrastructure/`, `tests/LIM.UnitTests/LisAdapter/`.

## Namespaces

`LIM.<ProjectName>.<Layer>` — слой определяет подпространство имён:

| Слой | Подпространство | Содержимое |
|---|---|---|
| Models | `LIM.ProjectName.Models` | Доменные сущности (EF-модели) |
| Dto | `LIM.ProjectName.Dto` | DTO для передачи данных |
| Contracts | `LIM.ProjectName.Contracts` | Интерфейсы сервисов |
| Services | `LIM.ProjectName.Services` | Реализации сервисов |
| Enums | `LIM.ProjectName.Enums` | Перечисления |
| Exceptions | `LIM.ProjectName.Exceptions` | Кастомные исключения |
| BaseObjects / BaseModels | `LIM.ProjectName.BaseObjects` | Базовые классы (BaseEntity, Lookup) |
| Extensions | `LIM.ProjectName.Extensions` | Extension-методы |
| Configuration | `LIM.ProjectName.Configuration` | Options-классы |
| Data | `LIM.ProjectName.Data` | DbContext, конфигурации EF, репозитории |
| Filters | `LIM.ProjectName.Filters` | MVC-фильтры |
| Messaging | `LIM.ProjectName.Messaging` | Работа с очередями (Outbox, Rebus) |
| Persistence | `LIM.ProjectName.Persistence` | Специфичная для проекта работа с БД |
| Api | `LIM.ProjectName.Api` | Контроллеры (LisAdapter) |
| Application | `LIM.ProjectName.Application` | Сервисы (LisAdapter) |
| Abstraction | `LIM.Connector.Abstraction` | Интерфейсы коннектора |
| Behavior | `LIM.Connector.Behavior.<Sub>` | Конкретные реализации хостов и обработчиков |
| Core | `LIM.Connector.Core` | Базовые классы коннектора |
| Protocols | `LIM.Connector.Protocols.<Sub>` | Протокольные реализации |
| Events | `LIM.Connector.Events` | События коннектора |
| Configuration | `LIM.ConnectionManagerAdapter.Configuration` | Options-классы (ConnectionManagerAdapter) |
| Controllers | `LIM.ConnectionManagerAdapter.Controllers` | REST-контроллеры управления коннекторами |
| Middleware | `LIM.ConnectionManagerAdapter.Middleware` | AuthMiddleware, RateLimitMiddleware |
| Models | `LIM.ConnectionManagerAdapter.Models` | DTO для REST-запросов и ответов |
| Services | `LIM.ConnectionManagerAdapter.Services` | IdempotencyService, CommandPublisher, InstrumentStatusCache |
| Configuration | `LIM.ConnectorHost.Configuration` | Options, маппинг конфигураций |
| Connectors | `LIM.ConnectorHost.Connectors` | ConnectorFactory, ConnectorInstance, ConnectorManager |
| Data | `LIM.ConnectorHost.Data` | InstrumentDataService (Redis + RabbitMQ) |
| Extensions | `LIM.ConnectorHost.Extensions` | Регистрация сервисов в DI |
| Health | `LIM.ConnectorHost.Health` | HeartbeatService, StatusReportingService |
| Messaging | `LIM.ConnectorHost.Messaging` | Обработчики Rebus-сообщений, Publisher |
| Persistence | `LIM.ConnectorHost.Persistence` | Локальное JSON-хранилище конфигурации |

**Важно:** `LIM.WebApi.csproj` задаёт `<RootNamespace>LIM.WebApp</RootNamespace>`. Все типы веб-API находятся в `LIM.WebApp.*`, а не `LIM.WebApi.*`.

## Naming conventions

- **Классы, интерфейсы, методы, публичные члены** — PascalCase: `InstrumentService`, `GetLookupAsync`, `IRepository`.
- **Приватные поля** — camelCase с префиксом `_`: `_repository`, `_logger`, `_cts`.
- **Приватные методы** — camelCase без префикса: `ApplyAudit()`.
- **Интерфейсы** — префикс `I`: `IInstrumentService`, `IRepository`, `IEntity`.
- **Options-классы** — суффикс `Options`: `ConnectorOptions`, `AdapterApiOptions`.
- **DTO** — суффикс `Dto` или смысловой: `InstrumentEntry`, `SubmitOrderRequest`.
- **Исключения** — суффикс `Exception`: `CommonException`, `OrderConflictException`.
- **Базовые классы** — суффикс `Base` или `Abstract`: `BaseEntity<T>`, `HostBase`, `MessageHandlerBase`.
- **Тестовые двойники** — префикс `Test`: `TestHost`, `TestTransportChannel`, `TestAstmClock`.
- **Фикстуры** — описательные имена: `MessageFixtures`.

## File organization

- Один файл — один тип (класс, интерфейс, record, enum).
- Файл называется по типу: `Instrument.cs` → `public class Instrument`.
- Файлы группированы по слоям в подкаталогах (см. таблицу namespaces выше).
- `Program.cs` — точка входа в проекте.
- `README.md` — в корне каждого проекта в `src/`.
- Тесты дублируют структуру: `src/LIM.Connector/Behavior/Host/AstmHost.cs` → `tests/LIM.UnitTests/Connector/Protocols/AstmHostTests.cs`.

## C# language rules

- **Target framework:** `net8.0`.
- `<Nullable>enable</Nullable>` — везде.
- `<ImplicitUsings>enable</ImplicitUsings>` — везде.
- **Top-level statements** — только в `Program.cs`. В остальных файлах — обычные namespace-объявления.
- **Global usings** — через `GlobalUsings.g.cs` или неявно (implicit usings). Не дублировать.
- **File-scoped namespaces** — предпочтительно: `namespace LIM.ProjectName.Models;` (без фигурных скобок).
- **Primary constructors** — для простых sealed-классов с зависимостями: `public sealed class OrderService(AdapterDbContext db, TimeProvider clock)`.
- **Records** — для неизменяемых DTO: `public sealed record SubmitOrderRequest(int Version, bool IsCancelled, OrderData Order);`.
- **Sealed** — помечать классы, которые не предназначены для наследования: `sealed class`, `sealed record`.
- **`ArgumentNullException.ThrowIfNull`** — вместо `null`-проверок с `throw new ArgumentNullException`.
- **`await using`** — для disposable-ресурсов (транзакции, коннекторы).
- **`ConfigureAwait(false)`** — в библиотеках (Connector, SharedKernel), не в приложениях (WebApi, LisAdapter).
- **`TimeProvider`** — вместо `DateTime.UtcNow` для тестируемости.
- **`CancellationToken ct`** — последний параметр методов, имя `ct` (не `cancellationToken`).

## Entity and domain patterns

- **BaseEntity\<TId\>** — базовый класс с `TId Id { get; set; }`. Наследуют все доменные сущности.
- **IEntity** — маркерный интерфейс для `BaseEntity`.
- **IJournaledEntity** — расширяет `IEntity` полями `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`.
- **BaseEntity\<int\>** — для справочных сущностей (Instrument, Manufacturer).
- **BaseEntity\<Guid\>** — для сущностей с глобальной уникальностью.
- **BaseEntity\<string\>** — для сущностей со строковым ключом.
- **Lookup** — базовая модель для справочных данных (`Id`, `LookupName`).
- **JournaledEntity** — для сущностей с аудитором (Order, OrderRevision, OutboxMessage).

## Service layer patterns

- **Интерфейс** в `Contracts/`, реализация в `Services/`.
- **AbstractService** — базовый класс с `_logger` и `_cts` (CancellationTokenSource).
- **IService** — маркерный интерфейс.
- **IRepository** — generic-репозиторий с `Record\<T\>()`, `AddAsync`, `UpdateAsync`, `DeleteAsync`.
- **EfRepository** — реализация на EF Core.
- Сервисы получают зависимости через конструктор (DI).
- Методы сервисов — `async Task\<T\>`.

## Exception handling

- **CommonException** — базовый класс с `ErrorCode`. Статические фабрики для частых случаев:
  - `CommonException.NotFound`
  - `CommonException.RecordExist`
  - `CommonException.FailedToSaveObject`
  - `CommonException.ArgumentOutException`
  - `CommonException.ReferencesToObjectNotFree`
- **Domain exceptions** — кастомные классы для специфичных ошибок: `OrderConflictException`.
- **HttpGlobalExceptionFilter** — глобальный фильтр в WebApi, перехватывает все исключения.
- `CommonException` возвращает `200 OK` с телом `AppResponce` (не 4xx/5xx).

## API patterns (WebApi)

- **BaseController** — базовый контроллер.
- **Версионирование** — ASP.NET Core API Versioning, контроллеры в `Controllers/v1/`.
- **AppResponce\<T\>** — обёртка ответа API: `AppResponce.Ok()`, `AppResponce<T>.Ok(value)`.
- **AppError** — структура ошибки: `ErrorCode`, `Message`.
- **FluentValidation** — валидация запросов.
- **Swagger** — Swashbuckle для документации.
- **Autofac** — DI-контейнер.

## Database patterns (Infrastructure)

- **AppDbContext** — основной DbContext, `partial class`.
- **Snake_case** — `UseSnakeCaseNamingConvention()` + ручное переименование таблиц через `ToSnakeCase()`.
- **UTC** — все `DateTime` конвертируются в UTC через `UtcConverter`.
- **Audit** — `ApplyAudit()` в `SaveChangesAsync()` заполняет `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`.
- **Configuration** — EF конфигурации в `Data/Configuration/<Entity>Configuration.cs`.
- **EntityTypeBuilderHelper / PropertyBuilderHelper** — вспомогательные методы для конфигурации.

## LisAdapter patterns

- **Persistence/** — `AdapterDbContext`, миграции, `DatabaseLock`.
- **Application/** — `OrderService`, `OrderValidation`, `ReceptionService`.
- **Api/** — контроллеры (`OrdersController`, `ReceivedResultsController`), `AdapterApiOptions`.
- **Messaging/** — `OutboxSender`, `RebusService`, `IncomingArchiveStep`.
- **Outbox/Inbox** — транзакционная запись в БД + публикация в RabbitMQ.
- **Идемпотентность** — проверка по внешнему ID и версии задания.
- **JSON-сериализация** — `JsonDefaults.Options` (статический `JsonSerializerOptions`).

## Connector patterns

- **Abstraction/** — интерфейсы: `IHost`, `IInstrumentDataService`, `IMessageHandler`, `ITransportChannel`.
- **Core/** — базовые классы: `HostBase`, `MessageHandlerBase`, `AstmMessageHandlerBase`, `Hl7MessageHandlerBase`, `AbstractTcpChannel`, `TcpChannelClient`, `TcpChannelServer`.
- **Behavior/Host/** — конкретные хосты: `AstmHost`, `MllpHost`, `MetascanHost`, `BeckmanCoulterHost`.
- **Behavior/MessageHandler/** — обработчики для конкретных приборов: `MiuraMessageHandler`, `Hl7MessageHandler`, `AstmMessageHandler`.
- **Protocols/** — протокольные реализации: `AstmFrameCodec`, `AstmSession`.
- **Configuration/** — `ConnectorOptions`, `MiuraOptions`, `ThermoFisherScentificOptions`.
- **ConsumerInstrumentId** — `Guid`, ключ операций обмена. `Instrument.Id` — `int`, модель оборудования.
- **Factory pattern** — `Connector` конструктор выбирает хост и обработчик по `InstrumentProfile`.

## Testing conventions

- **Фреймворк:** xUnit.
- **Моки:** Moq.
- **Категории:** `[Trait("Category", "Unit")]` или `[Trait("Category", "Integration")]` на классе.
- **Имена тестов:** `Метод_Условие_ОжидаемыйРезультат` (PascalCase, английский).
  - Пример: `Constructor_InstrumentProfile_CreatesMatchingHostAndHandler`
- **Порядок:** Arrange → Act → Assert. Короткие тесты разделяют части пустыми строками.
- **Theory / Fact:** `Theory` для вариантов сценария, `Fact` для отдельного поведения.
- **TestDoubles/** — моки, стабы, фейки: `TestHost`, `TestTransportChannel`, `TestAstmClock`.
- **Fixtures/** — тестовые данные: wire-записи, примеры сообщений.
- **Нет внешних зависимостей:** порты динамические, БД нет, приборы нет.
- **Нет `Thread.Sleep`** — использовать `CancellationToken`, `WaitAsync`, таймеры.
- **Все disposable-ресурсы** освобождаются (`await using`, `IDisposable`).
- **NullLogger** — логирование в тестах отключено.

## Правила работы с Git
- После создания любого нового файла обязательно выполняй `git add <путь_к_файлу>`, чтобы он отслеживался в Git.
- Не делай `git commit` без явного запроса.

## Build and run

Команды .NET (одинаково для Windows и Linux):
```bash
dotnet restore LimsMain.sln
dotnet build LimsMain.sln --no-restore
dotnet test tests/LIM.UnitTests/LIM.UnitTests.csproj --no-restore
dotnet publish src/LIM.WebApi/LIM.WebApi.csproj -c Release
```

Локальное окружение (PostgreSQL, RabbitMQ, Redis):
- **Windows (PowerShell + Docker):**
  ```powershell
  Copy-Item .env.example .env
  docker compose up -d --wait
  ```
- **Linux (bash + Podman):**
  ```bash
  cp .env.example .env
  podman compose up -d --wait
  ```

## Things to watch out for

1. **RootNamespace mismatch:** `LIM.WebApi.csproj` задаёт `LIM.WebApp`. Новые типы в веб-API используют `LIM.WebApp.*`.
2. **Target framework:** все проекты — `net8.0`. Не менять на `net9.0` или `net10.0`.
3. **EF-сущности ≠ контракты обмена:** модели в `Persistence/` не должны попадать в `SharedKernel/Messages/`.
4. **ConsumerInstrumentId (Guid) ≠ Instrument.Id (int):** ключ операций обмена — GUID конкретного прибора, `int` — модель.
5. **Snake_case в БД:** имена таблиц и колонок — snake_case. C#-свойства — PascalCase.
6. **UTC everywhere:** все `DateTime` — UTC. Конвертация в `AppDbContext.OnModelCreating`.
7. **Outbox/Inbox транзакционность:** запись в БД и публикация/подтверждение сообщения — одна транзакция.
8. **Идемпотентность:** повторные запросы распознаются по внешнему ID и версии.
9. **`AppResponce`** — опечатка в названии класса, не исправлять (совпадение с существующим кодом).

## Subagent & Local Server Rules (STRICT)
The model runs on a remote LAN server (`Strata`) with limited parallel slots. Follow these rules strictly:

1. **MAX 1 SUBAGENT PER TURN:** Never call the `task` tool more than **1 time** in a single response. Execute all subagent tasks strictly one by one.
2. **Prefer direct tools:** Do NOT spawn a subagent (`task`) to read 1–3 files, search for a function, or run a single command. Use `read`, `grep`, `glob`, or `bash` directly.
3. **Keep subagent tasks small:** Pass only target file paths and a short objective. Instruct the subagent to return a brief summary without dumping whole files.
