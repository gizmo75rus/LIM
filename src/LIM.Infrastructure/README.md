# LIM.Infrastructure

Инфраструктура менеджмента оборудования на .NET 8. Проект зависит от
`LIM.ApplicationCore` и `LIM.SharedKernel`; `LIM.WebApi` подключает его для работы
с БД, пользователями и сервисами. ApplicationCore не ссылается на Infrastructure.

## Состав

| Каталог | Реализация |
| --- | --- |
| `Data` | `AppDbContext`, конфигурации сущностей менеджмента и `EfRepository` |
| `Identity` | JWT через `AuthManager`, текущий пользователь HTTP и системный пользователь |
| `ServiceConfiguration` | Регистрация PostgreSQL/InMemory, Identity и операции инициализации БД |
| `Serilog` | Настройка логирования |
| `Helpers` | Вспомогательные настройки модели EF |

`EfRepository` реализует `IRepository` из SharedKernel. Чтение `Record<T>` использует
`AsNoTracking`; операции изменения вызывают `SaveChangesAsync`.
`ServiceModule` регистрирует реализации `IService` и `IRepository` через Autofac
с областью жизни lifetime scope.

Контекст использует PostgreSQL через Npgsql. Параметр подключения по умолчанию —
`ConnectionStrings:AppDbContext`. `AddInMemoryDbContext` нужен для изолированных тестов
и не заменяет проверку поведения настоящей PostgreSQL.

## Инициализация БД

| Метод | Поведение |
| --- | --- |
| `EnsureDbCreated` | Синхронно удаляет БД и создаёт заново |
| `EnsureDbCreatedAsync` | Создаёт отсутствующую БД через EF EnsureCreated |
| `EnsureDbDropCreatedAsync` | Асинхронно удаляет БД и создаёт заново |
| `MigrateDbContextAsync` | Вызывает EF MigrateAsync |

В репозитории нет набора EF-миграций Infrastructure. Наличие метода `MigrateDbContextAsync`
не означает, что схема менеджмента уже версионируется миграциями. В режиме Development
WebApi вызывает разрушающий `EnsureDbCreated`: используйте отдельную разработческую БД.

LisAdapter использует собственный `AdapterDbContext` и пересоздаёт свою БД в режиме Development, не подключая
этот проект. Локальный журнал ConnectorHost также реализован отдельно.

## Зависимости и подключение

Основные пакеты: EF Core 8, Npgsql, EFCore.NamingConventions, JwtBearer и Serilog.
Точные версии находятся в [LIM.Infrastructure.csproj](LIM.Infrastructure.csproj).
Проект используется через `ProjectReference`, например из корня репозитория:

```powershell
dotnet add src/LIM.WebApi/LIM.WebApi.csproj reference src/LIM.Infrastructure/LIM.Infrastructure.csproj
```

Тесты находятся в [LIM.UnitTests](../../tests/LIM.UnitTests/README.md): репозиторий
с InMemory, построение PostgreSQL-модели без соединения, текущий пользователь и JWT.
