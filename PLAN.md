# План доработки LIM — Атомарные шаги

> На основе анализа `CodeAnalysisResult.md`. Структурировано по приоритетам.

---

## 🔴 КРИТИЧНО → Шаг 1: API Research (маппинг тестов)

> Без этого невозможно связать анализ прибора с заданием ЛИС.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 1.1 | Создать DTO для Research (`ResearchDto`, `CreateResearchRequest`, `UpdateResearchRequest`) | `LIM.WebApi` / `LIM.ApplicationCore.Dto` | Поля: `ConsumerInstrumentId` (Guid), `TestCatalogId` (Guid), `InstrumentTestCode` (string), `ResearchName`? |
| 1.2 | Добавить методы в `IResearchService` / `ResearchService` | `LIM.ApplicationCore` | `CreateAsync`, `UpdateAsync`, `DeleteAsync`, `GetByConsumerInstrumentAsync` |
| 1.3 | Создать контроллер `ResearchController` (v1) | `LIM.WebApi` | GET Lookup, GET Detail, POST Create, PUT Update, DELETE — по аналогии с `TestCatalogController` |
| 1.4 | Добавить EF-конфигурацию `ResearchConfiguration` если нет | `LIM.Infrastructure` | Проверить `ToSnakeCase("researchs")` и связи FK |
| 1.5 | Написать unit-тесты для ResearchService | `LIM.UnitTests` | Arrange→Act→Assert для CRUD операций |
| 1.6 | Добавить миграцию EF если модель изменилась | `LIM.Infrastructure` | `dotnet ef migrations add` |

---

## 🔴 КРИТИЧНО → Шаг 2: Привязка результатов к заданиям по barcode

> Результат приходит в БД, но не связывается ни с одним заданием.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 2.1 | Добавить поле `OrderId` (Guid?) в `ReceivedTestResultEntity` | `LIM.LisAdapter` | Возможно новый столбец в таблице `test_results` |
| 2.2 | Реализовать логику поиска задания по barcode в `ReceptionService.ReceiveAsync` | `LIM.LisAdapter` | Поиск `StoredOrder` по `result.Barcode`, запись `OrderId` |
| 2.3 | Добавить валидацию Research-маппинга при приёме результата | `LIM.LisAdapter` | Проверить что `Research.InstrumentTestCode` совпадает с кодом теста из результата |
| 2.4 | Обработать случай «результат без найденного задания» | `LIM.LisAdapter` | Логирование, возможно отдельный статус `Unmatched` |
| 2.5 | Добавить unit-тесты для привязки barcode → Order | `LIM.UnitTests/LisAdapter` | Теории: barcode match, no match, multiple matches |
| 2.6 | Добавить миграцию EF для нового поля | `LIM.LisAdapter` | Миграция на `AdapterDbContext` |

---

## 🟡 ВАЖНО → Шаг 3: CRUD для Consumer, Instrument, Manufacturer

> GET Lookup и Detail есть, POST/PUT/DELETE отсутствуют.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 3.1 | Реализовать POST Create в `ConsumerController` | `LIM.WebApi` | Использовать существующий `CreateConsumerRequest` DTO |
| 3.2 | Реализовать PUT Update в `ConsumerController` | `LIM.WebApi` | `ModifyConsumerRequest` DTO |
| 3.3 | Реализовать DELETE в `ConsumerController` | `LIM.WebApi` | Проверка: нет ли привязанных ConsumerInstrument |
| 3.4 | Реализовать POST Create в `InstrumentController` | `LIM.WebApi` | Использовать существующий `CreateInstrumentRequest` DTO |
| 3.5 | Реализовать PUT Update в `InstrumentController` | `LIM.WebApi` | `ModifyInstrumentRequest` DTO |
| 3.6 | Реализовать DELETE в `InstrumentController` | `LIM.WebApi` | Проверка: нет ли привязанных ConsumerInstrument |
| 3.7 | Реализовать POST Create в `ManufacturerController` (если нет) | `LIM.WebApi` | По анализу — Create уже есть, проверить Update/Delete |
| 3.8 | Добавить unit-тесты для всех новых CRUD методов | `LIM.UnitTests` | Покрытие всех веток с проверкой FK-ограничений |

---

## 🟡 ВАЖНО → Шаг 4: REST-выдача QC и сырых данных

> `ReceivedQualityControlEntity` и `RawInstrumentDataEntity` хранятся в БД, но нет API.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 4.1 | Добавить endpoint `/quality-controls` в `ReceivedResultsController` | `LIM.LisAdapter` | Курсорная пагинация по аналогии с test results |
| 4.2 | Добавить DTO для QC-результатов (`QualityControlDto`) | `LIM.LisAdapter.Dto` | Поля из `ReceivedQualityControlEntity` |
| 4.3 | Добавить endpoint `/raw-data` в `ReceivedResultsController` | `LIM.LisAdapter` | Курсорная пагинация, фильтрация по ConsumerInstrumentId |
| 4.4 | Добавить DTO для сырых данных (`RawDataDto`) | `LIM.LisAdapter.Dto` | Base64-encoded payload + metadata |
| 4.5 | Написать unit-тесты для новых endpoints | `LIM.UnitTests/LisAdapter` | Mock AdapterDbContext, проверить пагинацию |

---

## 🟡 ВАЖНО → Шаг 5: Привязка результатов к TestCatalog/Research

> Результат содержит код теста — нужно сопоставить с Research маппингом.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 5.1 | При приёме результата найти Research по `InstrumentTestCode` + `ConsumerInstrumentId` | `LIM.LisAdapter` | В `ReceptionService.ReceiveAsync` после привязки к Order |
| 5.2 | Сохранить `ResearchId` в `ReceivedTestResultEntity` | `LIM.LisAdapter` | Для последующей выдачи с name/units/references |
| 5.3 | Добавить референсные значения в Research (reference range) | `LIM.ApplicationCore` / `LIM.Infrastructure` | Поля: `ReferenceLow`, `ReferenceHigh`, `ReferenceUnits`? |
| 5.4 | При выдаче результатов подставлять name из Research + reference ranges | `LIM.LisAdapter.Api` | В ответе `ReceivedTestResultDto` |

---

## 🟠 СРЕДНЕ → Шаг 6: Сообщения Rebus без обработчиков

> Четыре сообщения определены, но не имеют `IHandleMessages<>`.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 6.1 | Создать обработчик `HostHeartbeatHandler` в ConnectorHost | `LIM.ConnectorHost.Messaging` | Логирование heartbeat, обновление статуса |
| 6.2 | Создать обработчик `InstrumentStateChangedHandler` | `LIM.ConnectorHost.Messaging` | Обновление кэша статусов, возможно уведомление |
| 6.3 | Создать обработчик `ConnectorConfigurationDataHandler` | `LIM.ConnectorHost.Messaging` | Применение конфигурации при перезапуске |
| 6.4 | Зарегистрировать новые обработчики в DI (Autofac) | `LIM.ConnectorHost` | Проверить текущий механизм регистрации |
| 6.5 | Написать unit-тесты для новых обработчиков | `LIM.UnitTests/ConnectorHost` | Моки IInstrumentDataService, проверка логики |

---

## 🟠 СРЕДНЕ → Шаг 7: TTL политики назначений

> AssignmentStore хранит назначения бесконечно.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 7.1 | Добавить поле `LastSeen` / `ExpiresAt` в AssignmentSnapshot | `LIM.ConnectorHost` | Timestamp последнего обновления |
| 7.2 | Реализовать фоновый cleanup-таймер в ConnectorManager | `LIM.ConnectorHost.Connectors` | Удаление/пометка expired назначений |
| 7.3 | Автоматический запрос snapshot при потере связи > N минут | `LIM.ConnectorHost` | В `ConnectorSupervisionService` или отдельно |
| 7.4 | Добавить конфигурационный option для TTL | `LIM.ConnectorHost.Configuration` | `AssignmentTtlMinutes: int` |

---

## 🟠 СРЕДНЕ → Шаг 8: Распределённое ограждение (Redis lock)

> Один ConsumerInstrumentId может быть запущен на нескольких хостах.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 8.1 | Реализовать Redis-based distributed lock для ConsumerInstrumentId | `LIM.ConnectorHost` | Использовать Redlock или Redis SET NX EX |
| 8.2 | При старте хоста запрашивать лок перед запуском коннектора | `LIM.ConnectorHost.Connectors` | Если не получил — перейти в standby |
| 8.3 | Реализовать renewal (обновление TTL) лока при работе коннектора | `LIM.ConnectorHost` | Background task обновляет lock каждые N секунд |
| 8.4 | Обработка освобождения лока при сбое хоста | `LIM.ConnectorHost` | TTL автоматически истекает, следующий хост забирает |
| 8.5 | Написать интеграционные тесты (если возможно без Redis) | `LIM.UnitTests` | Mock distributed lock interface |

---

## 🟠 СРЕДНЕ → Шаг 9: Маршрутизация по клиникам

> Нет механизма маршрутизации команд к конкретному хосту.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 9.1 | Добавить `ConsumerId` в очередь RabbitMQ (topic exchange) | `LIM.LisAdapter` / `LIM.ConnectorHost` | Routing key: `orders.{consumerId}` |
| 9.2 | ConnectorHost подписывается на очереди своих приборов | `LIM.ConnectorHost.Messaging` | Динамическая регистрация подписок |
| 9.3 | ConnectionManagerAdapter — маршрутизация по ConsumerId | `LIM.ConnectionManagerAdapter` | Выбор очереди при публикации команд |

---

## 🔵 НИЗКИЙ → Шаг 10: Унификация DataDirection enum

> Два одинаковых enum в разных пространствах имён.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 10.1 | Определить единственный источник истины для `DataDirection` | Архитектурное решение | Вероятно — `LIM.SharedKernel.Enums` |
| 10.2 | Удалить дубликат из `LIM.ApplicationCore.Enums` | `LIM.ApplicationCore` | Заменить все uses на `SharedKernel.Enums.DataDirection` |
| 10.3 | Исправить все reference-сайты, собрать решение | Все проекты | `dotnet build LimsMain.sln` |

---

## 🔵 НИЗКИЙ → Шаг 11: Синхронизация InstrumentMessage между БД

> Сообщения из LisAdapter не попадают в WebApi для просмотра.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 11.1 | Создать API endpoint для просмотра сообщений от приборов | `LIM.WebApi` | GET `/instrument-messages` с курсорной пагинацией |
| 11.2 | Добавить маппинг `ReceivedInstrumentEvent` → `InstrumentMessageDto` | `LIM.WebApi` / `LIM.LisAdapter` | Возможно через отдельный сервис-клиент к LisAdapter или общую БД |
| 11.3 | Написать unit-тесты для нового endpoint | `LIM.UnitTests` | Mock IRepository<InstrumentMessage> |

---

## 🔵 НИЗКИЙ → Шаг 12: Экспорт результатов в приборы (завершение)

> Частично реализовано, нужно REST-инициирование и очередь.

| # | Задача | Проект | Детали |
|---|--------|--------|--------|
| 12.1 | Добавить REST endpoint для инициирования экспорта с произвольным результатом | `LIM.WebApi` | POST `/exports` с телом результата |
| 12.2 | Реализовать очередь экспорта с приоритетами | `LIM.ConnectorHost` | In-memory queue или Redis list |
| 12.3 | Добавить retry-логику для failed экспортов | `LIM.ConnectorHost` | Exponential backoff, dead letter |

---

## Рекомендуемый порядок выполнения

```
Фаза 1 (Критично, зависит друг от друга):
  Шаг 1 → Шаг 2 → Шаг 5
        ↑          ↑
        └── Шаг 5 зависит от Шага 1 и 2

Фаза 2 (Важно, параллельно):
  Шаг 3 (CRUD) ← можно делать параллельно с Фазами 1-2
  Шаг 4 (QC/Raw API) ← тоже параллельно

Фаза 3 (Средне, после критичного):
  Шаг 6 → Шаг 7 → Шаг 8 → Шаг 9

Фаза 4 (Низкий, по возможности):
  Шаг 10, 11, 12 — можно делать в любом порядке
```
