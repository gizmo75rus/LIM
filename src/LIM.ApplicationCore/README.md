# LIM.ApplicationCore

Библиотека .NET 8 доменной модели и сервисов менеджмента лабораторного оборудования, производителей и клиник (потребителей). Проект зависит от `LIM.SharedKernel`; `LIM.Infrastructure` реализует его контракты.

## Описание

Приложение управляет справочниками производителей, моделей оборудования и подключённых к клиникам приборов. Доменная модель отделена от инфраструктуры: EF-сущности и операции с БД находятся в `LIM.Infrastructure`.

## Модели

| Модель | Назначение |
| --- | --- |
| `Manufacturer` | Производитель оборудования (например, Sysmex, Beckman Coulter) |
| `Instrument` | Модель оборудования: производитель, модель, поддерживаемый протокол |
| `TestCatalog` | Мастер-справочник анализов на уровне модели прибора (`Guid` ключ) |
| `Consumer` | Клиника / ЛИС: наименование, версия ЛИС |
| `ConsumerInstrument` | Установленный прибор в клинике: серийный номер, адрес, порт, тип подключения, версия драйвера |
| `Research` | Исследование (assay), привязанное к прибору; реализует `IInstrumentTestMapping` |
| `InstrumentMessage` | Сообщение прибора с направлением и типом |
| `InstrumentEvent` | Событие прибора с типом и кодом ошибки |

`ConsumerInstrument` наследует `JournaledEntity<Guid>` и хранит стабильный идентификатор установленного прибора (`ConsumerInstrumentId`), который используется как ключ обмена с коннекторами. `TestCatalog` — мастер-справочник на уровне модели прибора, из него автоматически копируются анализы в `Research` при создании нового прибора. `Research` реализует `IInstrumentTestMapping`, связывая `ConsumerInstrumentId` + `TestId` → `InstrumentTestCode` + `InstrumentAssayNumber`.

Копирование выполняется вместе с созданием прибора; записи без кода создаются
отключёнными. `Research.IsEnabled` определяет доступность теста, а
`ConsumerInstrument.TestConfigurationVersion` используется для контроля изменений
полного набора через API менеджмента. Поля `LisTestId` и `MisTestId` — внешние
идентификаторы, отдельные от кода прибора.

## Сервисы

| Сервис | Интерфейс | Ответственность |
| --- | --- | --- |
| `ManufacturerService` | `IManufacturerService` | CRUD производителей |
| `InstrumentService` | `IInstrumentService` | CRUD моделей оборудования |
| `TestCatalogService` | `ITestCatalogService` | CRUD мастер-справочника анализов |
| `ConsumerService` | `IConsumerService` | CRUD клиник (потребителей) |
| `ConsumerInstrumentService` | `IConsumerInstrumentService` | Создание и список подключённых приборов, копирование анализов из мастера |
| `ResearchService` | `IResearchService` | Справочник и операции над исследованиями прибора |
| `InstrumentMessageService` | `IInstrumentMessageService` | Управление сообщениями приборов |

Сервисы наследуют `AbstractService` и реализуют операции над доменными моделями. Реализации репозиториев находятся в `LIM.Infrastructure.Data`.

## DTO

Проект содержит сериализуемые DTO для передачи данных между слоями:

| DTO | Назначение |
| --- | --- |
| `ManufacturerEntry` | Данные создания/обновления производителя |
| `ManufacturerDetail` | Полная информация о производителе |
| `InstrumentEntry` | Данные создания/обновления модели |
| `TestCatalogEntry` | Данные мастер-справочника анализов |
| `TestCatalogDetail` | Полная информация мастер-справочника анализов |
| `ConsumerEntry` | Данные создания клиники |
| `ConsumerDetail` | Полная информация о клинике |
| `ConsumerInstrumentEntry` | Данные подключения прибора |

## Перечисления

| Перечисление | Назначение |
| --- | --- |
| `ProtocolType` | Поддерживаемый протокол обмена (ASTM, HL7, TCP) |
| `ConnectionType` | Тип подключения прибора к сети |
| `Biomaterial` | Тип биоматериала |
| `MessageType` | Тип сообщения прибора |
| `DataDirection` | Направление передачи данных |
| `InstrumentEventType` | Тип события прибора |
| `ErrorCode` | Коды ошибок |

## Зависимости

### Внутренние
- `LIM.SharedKernel` — общие интерфейсы, базовые классы и контракты

### Внешние
- **Microsoft.EntityFrameworkCore** (v8.0.34) — ORM для работы с БД

## Структура

| Каталог | Содержимое |
| --- | --- |
| `Models` | Доменные модели: производители, оборудование, клиники, приборы |
| `Services` | Реализации сервисов менеджмента |
| `Contracts` | Интерфейсы сервисов |
| `Dto` | Сериализуемые DTO для передачи данных |
| `Enums` | Перечисления: протоколы, типы подключения, направления |
| `BaseObjects` | `BaseEntity<T>`, `JournaledEntity<T>`, `AbstractService` |
| `Exceptions` | `CommonException` — общие исключения домена |

## Подключение

Проект подключается через `ProjectReference`:

```powershell
dotnet add src/LIM.Infrastructure/LIM.Infrastructure.csproj reference src/LIM.ApplicationCore/LIM.ApplicationCore.csproj
dotnet add src/LIM.WebApi/LIM.WebApi.csproj reference src/LIM.ApplicationCore/LIM.ApplicationCore.csproj
```

`LIM.ApplicationCore` не ссылается на инфраструктуру. Реализации репозиториев и операции с БД находятся в `LIM.Infrastructure`.
