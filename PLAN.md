# План: Справочник анализов

## Контекст

### Текущее состояние
- `Research` (int key) — реализует `IInstrumentTestMapping`, связан с `Guid TestId` из `TestCatalog`
- `IInstrumentTestMapping` — данные хранятся в БД (таблица `researchs` в `lis_adapter`), JSON-конфиг удалён
- `ConsumerInstrument.Researchs` — навигация есть, `Research` привязан к `TestCatalog` через FK
- EF-миграций нет, схема создаётся через `EnsureDbCreated`

### Статус плана
Все 10 шагов плана реализованы.

### Целевая модель
- **TestCatalog** — мастер-справочник на уровне `Instrument.Id` (модель прибора), `Guid` ключ
- **Research** — персональный справочник на уровне `ConsumerInstrumentId`, копируется из мастера, может отличаться
- `Research` становится реализацией `IInstrumentTestMapping` (связывает `ConsumerInstrumentId` + `TestId` → `InstrumentTestCode` + `InstrumentAssayNumber`)

---

## Шаги

### Шаг 1. Сущность `TestCatalog` (ApplicationCore) ✅
- Создать `TestCatalog : JournaledEntity<Guid>` в `LIM.ApplicationCore/Models/`
- Свойства: `InstrumentId` (int FK), `Name` (string), `LisTestId` (string), `MisTestId` (string)
- Добавить `HashSet<TestCatalog> TestCatalogs` в `Instrument` (обратная навигация)

### Шаг 2. EF-конфигурация `TestCatalog` (Infrastructure) ✅
- Создать `TestCatalogConfiguration : IEntityTypeConfiguration<TestCatalog>`
- Настроить FK `InstrumentId` → `Instrument.Id` (cascade delete)
- Добавить `DbSet<TestCatalog>` в `AppDbContext`

### Шаг 3. Репозиторий `TestCatalog` (Infrastructure) ✅
- ~~Создать `ITestCatalogRepository : IRepository<TestCatalog, Guid>`~~ — пропущен: в кодовой базе используется единый `IRepository` с generic-методами, per-entity репозитории не применяются
- ~~Создать `EfTestCatalogRepository` (наследуется от `EfRepository<TestCatalog, Guid>`)~~ — пропущен: `EfRepository` уже покрывает CRUD
- Зарегистрировать в `ServiceModule` Autofac — не требуется

### Шаг 4. Сервис `TestCatalog` (ApplicationCore) ✅
- Создать `ITestCatalogService` с методами: `GetLookup`, `GetById`, `Create`, `Update`, `Delete`
- Создать `TestCatalogService` (наследуется от `AbstractService`)
- Зарегистрировать в `ServiceModule` — автоматически через assembly scanning

### Шаг 5. DTO и валидация `TestCatalog` (ApplicationCore / WebApi) ✅
- Создать DTO: `TestCatalogEntry`, `TestCatalogDetail`
- Создать запросы: `CreateTestCatalogRequest`, `ModifyTestCatalogRequest`
- Создать FluentValidation валидаторы

### Шаг 6. REST-контроллер `TestCatalog` (WebApi) ✅
- Создать `TestCatalogController : BaseController`
- Эндпоинты: GET (lookup/detail), POST, PUT, DELETE
- `/api/v1/test-catalog`

### Шаг 7. Рефакторинг `Research` — привязка к `TestCatalog`
- Изменить `Research`:
  - Убрать `ConsumerInstrumentId` FK (навигацию оставить как simple property без FK)
  - Добавить `TestId` (Guid FK → `TestCatalog.Id`)
  - Добавить `ConsumerInstrumentId` (Guid, простой FK, не navigation)
  - Сохранить `Code`, `Number`, `LisTestId`, `MisTestId`, `Name`, `Biomaterial`
- Обновить `ResearchConfiguration`:
  - Composite unique key: `(ConsumerInstrumentId, TestId)`
  - FK `TestId` → `TestCatalog.Id` (cascade)
  - FK `ConsumerInstrumentId` → `ConsumerInstrument.Id` (set null)

### Шаг 8. `Research` как реализация `IInstrumentTestMapping` ✅
- Добавить в `Research` свойства-мосты:
  - `string InstrumentTestCode => Code;` (computed)
  - `string? InstrumentAssayNumber => Number?.ToString();` (computed)
- Или: создать `ResearchTestMapping : IInstrumentTestMapping` как projection
- Обновить `AssignmentSnapshotService` в LisAdapter: читать маппинги из БД (через сервис) вместо JSON-конфига

### Шаг 9. Копирование из мастера при создании прибора ✅
- В `ConsumerInstrumentService` при создании нового `ConsumerInstrument`:
  - Найти все `TestCatalog` для `InstrumentId` нового прибора
  - Скопировать каждый в `Research` для нового `ConsumerInstrumentId`
  - `Code` и `Number` копируются как значения по умолчанию (могут быть изменены позже)

### Шаг 10. Обновление SharedKernel-контрактов и тесты ✅
- Обновить `InstrumentTestMappingData` — убедиться, что сериализация совместима
- Написать unit-тесты для:
  - Сервиса `TestCatalog` CRUD
  - Логики копирования из мастера
  - Маппинга `Research` → `IInstrumentTestMapping`
- Обновить README.md в соответствующих проектах

---

## Зависимости между шагами

```
Шаг 1 → Шаг 2 → Шаг 3 → Шаг 4 → Шаг 5 → Шаг 6
                                          ↑
Шаг 7 (Research рефакторинг) — независим, но требует Шаг 1
                                          ↓
Шаг 8 (Research → IInstrumentTestMapping) — требует Шаг 7 + Шаг 6
                                          ↓
Шаг 9 (копирование из мастера) — требует Шаг 4 + Шаг 7
                                          ↓
Шаг 10 (тесты и контракты) — требует Шаг 6 + Шаг 8 + Шаг 9
```

---

## Что не входит в план (отложено)
- Референсные значения (не нужно)
- Версионирование справочника (не нужно)
- Синхронизация обратно в мастер (не нужно)
- REST-выдача QC и архивных событий (уже в backlog README)
