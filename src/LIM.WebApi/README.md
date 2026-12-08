# LIM.WebApi

REST API .NET 8 для менеджмента лабораторного оборудования. Приложение предоставляет CRUD-операции для производителей, моделей оборудования, клиник и подключённых приборов.

## Описание

`LIM.WebApi` — веб-приложение на ASP.NET Core 8, которое обслуживает REST API для управления справочниками и оборудованием. Приложение зависит от `LIM.ApplicationCore` (доменная модель), `LIM.Infrastructure` (EF Core/Npgsql, Identity/JWT) и `LIM.SharedKernel` (общие интерфейсы).

## REST API

Все эндпоинты находятся в версии `v1` и используют API versioning (`Asp.Versioning`).

### Производители

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/manufacturers` | Справочник производителей |
| `GET` | `/api/v1/manufacturers/{id}` | Детали производителя |
| `POST` | `/api/v1/manufacturers` | Создать производителя |
| `PUT` | `/api/v1/manufacturers/{id}` | Обновить производителя |
| `DELETE` | `/api/v1/manufacturers/{id}` | Удалить производителя |

### Оборудование

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/instruments` | Справочник моделей оборудования |
| `GET` | `/api/v1/instruments/{id}` | Детали модели |
| `POST` | `/api/v1/instruments` | Создать модель |
| `PUT` | `/api/v1/instruments/{id}` | Обновить модель |
| `DELETE` | `/api/v1/instruments/{id}` | Удалить модель |

### Клиники (потребители)

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/consumers` | Справочник клиник |
| `GET` | `/api/v1/consumers/{id}` | Детали клиники |
| `POST` | `/api/v1/consumers` | Создать клинику |
| `PUT` | `/api/v1/consumers/{id}` | Переименовать клинику |
| `DELETE` | `/api/v1/consumers/{id}` | Удалить клинику |

### Приборы

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/consumer-instruments` | Список приборов клиники |
| `POST` | `/api/v1/consumer-instruments` | Подключить прибор |
| `PUT` | `/api/v1/consumer-instruments/{id}` | Обновить прибор |
| `DELETE` | `/api/v1/consumer-instruments/{id}` | Отключить прибор |

### Мастер-справочник анализов

| Метод | Путь | Описание |
| --- | --- | --- |
| `GET` | `/api/v1/test-catalog/{instrumentId:int}` | Справочник анализов для модели прибора |
| `GET` | `/api/v1/test-catalog/{id:guid}` | Детали записи справочника |
| `POST` | `/api/v1/test-catalog` | Создать запись справочника |
| `PUT` | `/api/v1/test-catalog/{id:guid}` | Обновить запись справочника |
| `DELETE` | `/api/v1/test-catalog/{id:guid}` | Удалить запись справочника |

## Аутентификация и авторизация

Аутентификация реализована через JWT-токены. Middleware настраивается через `AddJwtAuthorization` из `LIM.Infrastructure.Identity`. Запросы требуют заголовок `Authorization: Bearer <token>`.

## Валидация

Валидация запросов выполняется через FluentValidation. Кастомный фильтр `ValidationResultFilter` преобразует ошибки валидации в стандартизированный формат ответа. Глобальный фильтр `HttpGlobalExceptionFilter` перехватывает необработанные исключения.

## Swagger

В режиме Development Swagger UI доступен автоматически. Генерация документации включена через `AddSwaggerGen`.

## Инициализация БД

В режиме Development вызывается `EnsureDbCreated`, который удаляет и заново создаёт базу данных. Этот режим подходит только для отдельной разработческой БД; для production используйте миграции.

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
