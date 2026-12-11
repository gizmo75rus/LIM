# LIM.WebApi

REST API .NET 8 для прототипа менеджмента лабораторного оборудования.

## Описание

`LIM.WebApi` — веб-приложение на ASP.NET Core 8, которое обслуживает REST API для управления справочниками и оборудованием. Приложение зависит от `LIM.ApplicationCore` (доменная модель), `LIM.Infrastructure` (EF Core/Npgsql, Identity/JWT) и `LIM.SharedKernel` (общие интерфейсы).

## REST API

Все эндпоинты находятся в версии `v1` и используют API versioning (`Asp.Versioning`).

### Тесты установленного прибора

`GET /api/v1/instruments/{consumerInstrumentId}/tests` возвращает набор и его
`version`. `PUT` с `{ "version": "...", "tests": [...] }` заменяет настройки:
каждая запись содержит `testId`, `name`, `instrumentTestCode`, необязательный
`instrumentAssayNumber`, `lisTestId`, `misTestId` и `isEnabled`. Тесты должны
принадлежать мастер-каталогу модели; пропущенные записи отключаются, а не удаляются.
Изменение со старой версией возвращает 409. Прежние операции изменения отдельных
`Research` заменены этим API набора.

Для приёма запросов через DMZ секция `TestConfigurationMessaging` задаёт очередь
менеджера, очередь шлюза, подключение к общему RabbitMQ и exchanges. Ответы на
повторные сообщения сохраняются вместе с изменением, поэтому повтор команды не
применяет её второй раз. LisAdapter периодически запрашивает актуальное состояние.

### Производители

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/Manufacturer/LookUp` | Справочник производителей |
| `GET` | `/api/v1/Manufacturer/Detail/{id}` | Детали производителя |
| `POST` | `/api/v1/Manufacturer/Create` | Создать производителя |
| `PUT` | `/api/v1/Manufacturer/Rename/{id}` | Переименовать производителя |
| `DELETE` | `/api/v1/Manufacturer/Delete/{id}` | Удалить производителя |

### Оборудование

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/Instruments/LookUp` | Справочник моделей оборудования |
| `GET` | `/api/v1/Instruments/Detail/{id}` | Детали модели |
| `POST` | `/api/v1/Instruments/Create` | Создать модель |
| `PUT` | `/api/v1/Instruments/Update/{instrumentId}` | Обновить модель |
| `DELETE` | `/api/v1/Instruments/Delete/{instrumentId}` | Удалить модель |

### Клиники (потребители)

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/Consumers/LookUp` | Справочник клиник |
| `GET` | `/api/v1/Consumers/Detail/{id}` | Детали клиники |
| `POST` | `/api/v1/Consumers/Create` | Создать клинику |
| `PUT` | `/api/v1/Consumers/Rename/{id}` | Переименовать клинику |
| `DELETE` | `/api/v1/Consumers/Delete/{id}` | Удалить клинику |

### Приборы

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/ConsumerInstrument/Lookup?consumerId={id}` | Список приборов клиники |
| `POST` | `/api/v1/ConsumerInstrument/AddInstrument` | Добавить прибор |

### Мастер-справочник анализов

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/TestCatalog/{instrumentId:int}` | Справочник анализов для модели прибора |
| `GET` | `/api/v1/TestCatalog/{id:guid}` | Детали записи справочника |
| `POST` | `/api/v1/TestCatalog` | Создать запись справочника |
| `PUT` | `/api/v1/TestCatalog/{id:guid}` | Обновить запись справочника |
| `DELETE` | `/api/v1/TestCatalog/{id:guid}` | Удалить запись справочника |

## Аутентификация и авторизация

JWT middleware зарегистрирован, но `[Authorize]` у базового контроллера отключён;
запросы к контроллерам сейчас не требуют токена. Слой аутентификации и авторизации
находится в разработке и не является готовой защитой прототипа.

## Валидация

Валидация запросов выполняется через FluentValidation. Кастомный фильтр `ValidationResultFilter` преобразует ошибки валидации в стандартизированный формат ответа. Глобальный фильтр `HttpGlobalExceptionFilter` перехватывает необработанные исключения.

## Swagger

В режиме Development Swagger UI доступен автоматически. Генерация документации включена через `AddSwaggerGen`.

## Инициализация БД

В режиме Development `EnsureDbCreated` удаляет и создаёт БД заново. Используйте
отдельную разработческую БД. Набора миграций менеджмента в репозитории нет.

## Сборка и запуск

```powershell
dotnet restore src/LIM.WebApi/LIM.WebApi.csproj
dotnet build src/LIM.WebApi/LIM.WebApi.csproj --no-restore
dotnet run --project src/LIM.WebApi
```

## Docker

Dockerfile находится в корне проекта:

```powershell
docker build -f src/LIM.WebApi/Dockerfile -t lim-webapi .
docker run --rm -p 8080:80 lim-webapi
```

Контейнер слушает HTTP-порт 80. Подключение к PostgreSQL и остальные настройки передаются через переменные окружения.

## Зависимости

### Внутренние
- `LIM.ApplicationCore` — доменная модель и сервисы
- `LIM.Infrastructure` — EF Core, Identity, JWT
- `LIM.SharedKernel` — общие интерфейсы и контракты

### Внешние
- **Asp.Versioning.Http** (v6.4.0) — версионирование API
- **Asp.Versioning.Mvc.ApiExplorer** (v6.4.0) — exploration версий
- **Autofac.Extensions.DependencyInjection** (v8.0.0) — DI-контейнер
- **FluentValidation** (v11.5.2) — валидация
- **FluentValidation.AspNetCore** (v11.3.0) — интеграция с ASP.NET
- **Swashbuckle.AspNetCore** (v6.2.3) — Swagger/OpenAPI
- **Microsoft.Extensions.DependencyInjection** (v8.0.1) — DI

## Структура

| Каталог | Содержимое |
| --- | --- |
| `Controllers/v1` | REST-контроллеры: производители, оборудование, клиники, приборы |
| `Controllers` | `BaseController` — базовый контроллер |
| `Models` | DTO запросов: `CreateInstrumentRequest`, `ModifyInstrumentRequest`, `ConsumerAddInstrumentRequest` |
| `Filters` | `HttpGlobalExceptionFilter`, `ValidationResultFilter` |
| `Extensions` | `HttpExtensions`, `FluentValidatorExtension` |
| `ServiceConfigurations` | `AuthorizationConfig`, `VersioningConfig` |
