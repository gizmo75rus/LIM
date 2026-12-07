# LIM.ConnectionManagerAdapter

REST API-адаптер в DMZ для управления коннекторами через HTTP.

## Назначение

- Предоставляет REST API для управления коннекторами из DMZ
- Преобразует HTTP-запросы в Rebus-команды для RabbitMQ
- Кэширует статусы коннекторов из отчётов HostStatusReport
- Обеспечивает idempotency для защит от дублирования запросов

## REST API

| Метод | Путь | Описание |
|-------|------|----------|
| `POST` | `/api/v1/connectors` | Применить конфигурацию |
| `DELETE` | `/api/v1/connectors/{id}` | Удалить коннектор |
| `POST` | `/api/v1/connectors/{id}/restart` | Перезапустить коннектор |
| `GET` | `/api/v1/connectors` | Список всех коннекторов |
| `GET` | `/api/v1/connectors/{id}` | Статус конкретного коннектора |
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness probe |

## Idempotency

Двухуровневая защита:

1. **Adapter (кэш ответов):** `idempotencyKey` → сохранённый HTTP-ответ в Redis (TTL 24ч)
2. **ConnectorHost (защита от дубликатов):** долговечный локальный журнал команды и её завершения (без TTL Redis)

## Сериализация и конфигурация Rebus

REST, Redis и Rebus используют `System.Text.Json`. Общие настройки JSON находятся
в `LIM.SharedKernel.Serialization.LimJson`, настройки сообщений — в
`LimRebusSerialization`. Используется один Autofac-контейнер для контроллеров,
обработчиков и общего кеша статусов.

Rebus читает `ConnectionManagerAdapter:RabbitMQConnection`; обязательный параметр
`Queue` по умолчанию задан как `lim.connection-manager-adapter`. Сервис жизненного
цикла создаёт подписки перед запуском обработки. Правила совместимости и настройка
exchanges описаны в [SharedKernel](../LIM.SharedKernel/README.md#json-и-совместимость-rebus).

## Зависимости

- RabbitMQ — для публикации команд в Rebus
- Redis — для кэширования статусов и idempotency

##  LIM.ConnectionManagerAdapter (DMZ)

Отдельный сервис в DMZ — мост между менеджером оборудования и RabbitMQ.

```
src/LIM.ConnectionManagerAdapter/
├── LIM.ConnectionManagerAdapter.csproj
├── Program.cs
├── appsettings.json
├── appsettings.Development.json
├── README.md
│
├── Controllers/
│   ├── ConnectorsController.cs        # REST endpoints для управления коннекторами
│   └── HealthController.cs            # /health, /ready
│
├── Services/
│   ├── IdempotencyService.cs          # Redis-based idempotency (TTL 24ч для кэша ответов)
│   ├── CommandPublisher.cs            # HTTP → Rebus-команды в RabbitMQ
│   └── InstrumentStatusCache.cs       # Кэширование статусов из HostStatusReport
│
├── Models/
│   ├── ConnectorConfigurationDto.cs   # DTO для REST-запросов
│   ├── ConnectorStatusDto.cs          # DTO для REST-ответов
│   └── IdempotencyKey.cs              # Генерация/валидация idempotency key
│
└── Middleware/
    ├── AuthMiddleware.cs              # API key / JWT аутентификация
    └── RateLimitMiddleware.cs         # Rate limiting (клиент → адаптер)
```

### Топология

```
┌─────────────────────────────────────────────────────────────┐
│                        DMZ                                 │
│  ┌─────────────────────────────────────────────────────┐    │
│  │  Connection Manager Adapter (REST API)              │    │
│  │  - Аутентификация                                   │    │
│  │  - Rate limiting                                    │    │
│  │  - Валидация запросов                               │    │
│  │  - Idempotency cache (Redis, TTL 24ч)               │    │
│  └──────────────────┬──────────────────────────────────┘    │
│                     │ Rebus/RabbitMQ (internal)             │
└─────────────────────┼──────────────────────────────────────┘
                      │
┌─────────────────────┼──────────────────────────────────────┐
│   Internal Network                                  │      │
│                     │                                   │      │
│  ┌──────────────────┴──────────────────────────────────┐ │      │
│  │  RabbitMQ                                           │ │      │
│  └──────────────────┬──────────────────────────────────┘ │      │
│                     │                                   │      │
│  ┌──────────────────┴──────────────────────────────────┐ │      │
│  │  ConnectorHost (фоновое приложение)                 │ │      │
│  └─────────────────────────────────────────────────────┘ │      │
└─────────────────────────────────────────────────────────────┘
```

### REST API

| Метод | Путь | Описание | Ответ |
|-------|------|----------|-------|
| `POST` | `/api/v1/connectors` | Применить конфигурацию | `202 Accepted` + idempotency key |
| `DELETE` | `/api/v1/connectors/{id}` | Удалить коннектор | `202 Accepted` |
| `POST` | `/api/v1/connectors/{id}/restart` | Перезапустить коннектор | `202 Accepted` |
| `GET` | `/api/v1/connectors` | Список всех коннекторов | `200 OK` (из кэша) |
| `GET` | `/api/v1/connectors/{id}` | Статус конкретного коннектора | `200 OK` (из кэша) |

### Тело запроса (создание/обновление)

```json
{
  "idempotencyKey": "uuid-v4",
  "instrument": {
    "consumerInstrumentId": "guid",
    "profile": "Saphir400",
    "systemName": "LAB-01",
    "analyzerName": "Saphir",
    "transportMode": "Server",
    "hostAddress": "192.168.1.100",
    "port": 20000,
    "exportInterval": "00:00:30",
    "compatibility": null
  }
}
```

### Ответ (202 Accepted)

```json
{
  "accepted": true,
  "idempotencyKey": "uuid-v4",
  "message": "Configuration accepted for processing"
}
```

Команды отправляются непосредственно в `ConnectionManagerAdapter:ConnectorHostQueue`.
`TargetHostId` должен соответствовать целевому хосту; `*` предназначен для локальной
конфигурации с единственным хостом. Подтверждение RabbitMQ не означает завершения
операции коннектора. У разных хостов должны быть разные входящие очереди.
