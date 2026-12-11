# LIM

Laboratory Infrastructure Management — менеджмент лабораторного оборудования и
обмен заданиями и результатами между ЛИС клиники и анализаторами.

## Статус проекта

LIM находится на стадии прототипа. Полноценные слои аутентификации и авторизации
будут добавлены на следующем этапе. Существующие механизмы проверки доступа носят
предварительный характер и не обеспечивают защиту всей системы.

## Состав решения

Все проекты нацелены на .NET 8. Для сборки из корня нужен SDK, указанный в
`global.json` (10.0.114 с разрешённым roll-forward), для запуска —
.NET 8 и, для веб-приложений, ASP.NET Core 8 Runtime.

| Проект | Текущая ответственность |
| --- | --- |
| [LIM.ApplicationCore](src/LIM.ApplicationCore/README.md) | Модель и сервисы менеджмента оборудования, производителей и клиник |
| [LIM.Infrastructure](src/LIM.Infrastructure/README.md) | EF Core/Npgsql, репозиторий, Identity/JWT и инфраструктура менеджмента |
| [LIM.WebApi](src/LIM.WebApi/README.md) | REST API менеджмента оборудования |
| [LIM.SharedKernel](src/LIM.SharedKernel/README.md) | Общие интерфейсы, DTO сообщений, перечисления, JSON и настройка Rebus |
| [LIM.Connector](src/LIM.Connector/README.md) | TCP, ASTM/HL7, профили приборов и обработчики сообщений |
| [LIM.ConnectorHost](src/LIM.ConnectorHost/README.md) | Запуск коннекторов, локальная конфигурация, долговечный журнал и Outbox |
| [LIM.LisAdapter](src/LIM.LisAdapter/README.md) | REST заданий и результатов для ЛИС, собственная PostgreSQL, Inbox/Outbox |
| [LIM.ConnectionManagerAdapter](src/LIM.ConnectionManagerAdapter/README.md) | REST-команды управления хостом через Rebus и кэш отчётов состояния |
| [LIM.UnitTests](tests/LIM.UnitTests/README.md) | Общий проект тестов xUnit: контракты, протоколы, хост, адаптеры и инфраструктура |

## Сборка и запуск

Из корня репозитория:

```powershell
dotnet restore LimsMain.sln
dotnet build LimsMain.sln --no-restore
dotnet test tests/LIM.UnitTests/LIM.UnitTests.csproj --no-restore
dotnet publish src/LIM.WebApi/LIM.WebApi.csproj -c Release
```

Приложения имеют отдельные `appsettings.json`. Конфигурация менеджмента
`ConnectionStrings:AppDbContext` отличается от `ConnectionStrings:AdapterDatabase`
адаптера ЛИС. В режиме Development `LIM.WebApi` вызывает `EnsureDbCreated`, который
удаляет и заново создаёт БД менеджмента. LisAdapter в режиме Development также
удаляет и заново создаёт всю свою БД средствами EF Core. Для каждого приложения
используйте отдельную разработческую БД: все данные в ней будут удалены.

Dockerfile WebApi находится в `src/LIM.WebApi/Dockerfile`:

```powershell
docker build -f src/LIM.WebApi/Dockerfile -t lim-webapi .
docker run --rm -p 8080:80 lim-webapi
```

Контейнер слушает HTTP-порт 80. Подключение к PostgreSQL и остальные настройки
передаются для окружения развёртывания. Compose ниже запускает инфраструктуру,
а приложения LIM запускаются отдельно из IDE или через `dotnet run`.

## Локальное тестовое окружение

[`compose.yaml`](compose.yaml) содержит PostgreSQL 17, RabbitMQ 4 с management UI
и Redis 8. Нужен Docker Engine с Compose v2 и поддержкой Linux-контейнеров.

```powershell
Copy-Item .env.example .env
docker compose config --quiet
docker compose up -d --wait
docker compose ps
```

`.env` исключён из Git. Значения в `.env.example` предназначены для локального
тестирования. Порты привязаны к `127.0.0.1`; их можно изменить через `*_PORT`.

| Сервис | Адрес по умолчанию |
| --- | --- |
| PostgreSQL | `localhost:5432`, БД `lim_adapter`, пользователь `lim` |
| RabbitMQ AMQP | `localhost:5672`, пользователь `lim`, virtual host `lim` |
| RabbitMQ Management | [http://localhost:15672](http://localhost:15672) |
| Redis | `localhost:6379`, пароль из `REDIS_PASSWORD` |

Каждый сервис использует отдельный именованный том; у Redis включён AOF. Схему
БД адаптера создаёт EF Core при запуске LisAdapter в режиме Development после удаления прежней БД.
Учётной записи PostgreSQL нужны права на удаление и создание этой БД. Изменение `.env` также не
меняет пользователей и пароли в уже созданных хранилищах PostgreSQL/RabbitMQ.

Запуск LisAdapter с параметрами неизменённого `.env.example`:

```powershell
$env:ConnectionStrings__AdapterDatabase = 'Host=localhost;Port=5432;Database=lim_adapter;Username=lim;Password=lim_postgres_local_only'
$env:RabbitMQ__ConnectionString = 'amqp://lim:lim_rabbit_local_only@localhost:5672/lim'
$env:AdapterApi__SourceId = 'local-lis'
$env:AdapterApi__ApiKey = 'local-lis-test-api-key-at-least-32-characters'
$env:AdapterApi__AllowedInstrumentIds__0 = 'c2637d04-7c6d-4b26-a290-4ef47bbd1001'
dotnet run --project src/LIM.LisAdapter --urls http://localhost:5080
```

Compose читает `.env`, но не экспортирует его в процесс `dotnet`. Для Host и
ConnectionManagerAdapter также задайте их собственные подключения RabbitMQ и Redis:
значения из `appsettings.json` не совпадают с паролями и virtual host Compose.
Имена пользователя, пароль и virtual host в URI AMQP требуют URL-кодирования.
В сети Compose сервисы доступны по именам `postgres`, `rabbitmq`, `redis`.

PostgreSQL-тесты адаптера создают и удаляют отдельные временные БД. Для их запуска
нужна выделенная тестовая среда и учётная запись с правом создания БД:

```powershell
$env:LIM_ADAPTER_TEST_POSTGRES = $env:ConnectionStrings__AdapterDatabase
dotnet test tests/LIM.UnitTests/LIM.UnitTests.csproj --filter FullyQualifiedName~LisAdapter
```

Без этой переменной сценарии PostgreSQL явно пропускаются. Остальные тесты работают
без внешних БД и RabbitMQ; TCP-сценарии используют loopback.

```powershell
docker compose logs -f
docker compose stop
docker compose down
```

`stop` останавливает контейнеры, `down` также удаляет контейнеры и сеть, сохраняя тома.
`docker compose down --volumes` удаляет данные всего тестового окружения.

## Архитектура интеграции с ЛИС

ConnectorHost размещается в сети клиники. Менеджмент оборудования и его REST-адаптер
могут размещаться внутри клиники или за её пределами. Текущий код использует прямые
подключения сервисов к RabbitMQ; отдельная синхронизация между площадками, регистрация
хостов и автоматическая маршрутизация по клиникам остаются задачами развития.

```mermaid
flowchart LR
    Management["Менеджмент оборудования"] -->|REST| CMA["LIM.ConnectionManagerAdapter"]
    Management <-->|Rebus: конфигурация тестов| MQ
    CMA <-->|Rebus| MQ["RabbitMQ"]
    subgraph Clinic["Сеть клиники"]
        LIS["ЛИС клиники"] <-->|REST| Adapter["LIM.LisAdapter"]
        Adapter <--> PG["PostgreSQL адаптера"]
        Adapter <-->|Rebus| MQ
        MQ <--> Host["LIM.ConnectorHost"]
        Host <--> Devices["Анализаторы"]
        Host <--> Journal["Локальный журнал и конфигурация"]
        Host --> Redis["Redis: производное зеркало назначений"]
    end
    CMA --> ResponseCache["Redis: кэш HTTP-ответов"]
```

ЛИС работает через REST адаптера. Её собственная БД может быть MSSQL, PostgreSQL,
Oracle и другой: чтение этой БД и преобразование данных остаются на стороне ЛИС.
PostgreSQL адаптера и БД менеджмента имеют отдельные контексты и схемы.

### Контракты и идентификаторы

Контракты находятся в `LIM.SharedKernel.Contracts`, сериализуемые DTO — в `Messages`.
Ключ обмена — `ConsumerInstrumentId` (`Guid`), идентификатор установленного прибора.
`Instrument.Id` (`int`) обозначает модель оборудования.

`IOrder` — задание на набор тестов из одной пробирки с `Barcode` и типом биоматериала.
`IOrderedTest.TestId` ссылается на анализ LIM; для новых заданий LisAdapter фиксирует
код и номер assay в назначении, для прежних используется `IInstrumentTestMapping`.
Дата забора с часовым смещением обязательна при приёме задания через LisAdapter.
Пол, возраст на указанный момент
и беременность входят в `IPatientContext`; ФИО и дата рождения не требуются контрактом.
`Research` связывает установленный прибор с записью мастер-каталога `TestId` (`Guid`).
ЛИС может передать `LisTestId`; результат сопоставляется с сохранённым назначением
при однозначном соответствии, иначе остаётся непривязанным.

Все коннекторы используют общий асинхронный `IInstrumentDataService` с отменой.
Пациентские результаты, QC, входящие задания прибора, протокольные записи,
логические сообщения и байты транспорта имеют отдельные контракты.

### Поток назначений

1. ЛИС передаёт полное задание, его новую версию, отмену или завершение через REST LisAdapter.
2. PostgreSQL фиксирует задание, историю версии и Outbox в одной транзакции.
3. Outbox отправляет `OrderChanged` в настроенную очередь хоста.
4. Хост сохраняет локальную копию. Полный `AssignmentSnapshot` восстанавливает
   назначения, отмены и маппинг; изменения после запроса снимка сохраняют приоритет.
5. Обработчик отвечает прибору из локальной копии с точным фильтром по штрихкоду.

До первого полного снимка `IsReady = false`; это отличается от готового пустого
списка. Синхронного запроса в ЛИС при каждом запросе прибора нет. Срок актуальности
локальной копии пока не ограничен TTL; политика её устаревания требует согласования.
Повторы REST распознаются по источнику, GUID задания и версии, а не только по
`ExternalOrderId`.

### Приём результатов и экспорт

Входящий TCP-фрагмент сначала сохраняется на диске хоста, затем передаётся протоколу.
Таким образом, протокольный ACK не опережает сохранение исходных байтов.
Логический разбор и приём результатов могут завершаться позже. Outbox хоста
отправляет данные адаптеру; PostgreSQL сохраняет их с Inbox в одной транзакции.

Пациентские результаты и QC хранятся отдельно. Сырые байты сохраняются как `bytea`,
другие события — в `instrument_events`. ЛИС читает пациентские результаты по курсору
и отдельно подтверждает применение. Результат сопоставляется с зафиксированным
назначением только при однозначном соответствии; неоднозначные и непривязанные
результаты также доступны через REST.

Отдельный `ExportResultData` задаёт отправку результата в прибор; сейчас этот поток
используется Metascan. После успешной передачи хост создаёт `ExportDeliveryCompleted`.
Приём REST, подтверждение RabbitMQ, протокольный ACK и применение ЛИС — разные этапы.
Повторы доставки допустимы; гарантии распределённого exactly-once нет.

### Управление и автономная работа

Host восстанавливает локальную конфигурацию и назначения после перезапуска без
внешнего менеджмента. Подключение Rebus и зеркало Redis работают в фоне. Redis не
является единственным хранилищем результатов или подтверждений.

Команды применения, удаления и перезапуска адресуются одной настроенной очереди
и `TargetHostId`. Хост журналирует начало и завершение команды. Замена конфигурации
останавливает старый экземпляр; supervisor повторяет аварийный запуск.
Один прибор должен обслуживаться одним активным хостом: распределённого ограждения
владельца нет, и пропавший heartbeat сам по себе не разрешает запуск второго хоста.

### Следующие этапы

- Проверка сопоставления результатов в полном цикле и согласование референсных значений.
- Регистрация хостов, маршрутизация по клиникам и синхронизация с внешним менеджментом.
- Политика актуальности назначений при потере связи с ЛИС.
- Повторный разбор сохранённого обмена после аварии и политика очистки журналов.
- REST-выдача QC и остальных архивных событий; сейчас они сохраняются без отдельного API.
- Проверка полного цикла с реальными приборами и инфраструктурными отказами.
