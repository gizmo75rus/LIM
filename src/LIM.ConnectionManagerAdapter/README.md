# LIM.ConnectionManagerAdapter

REST API .NET 8 для управления ConnectorHost через Rebus/RabbitMQ. Сервис может
размещаться в DMZ; сетевой доступ к брокеру и Redis задаётся при развёртывании.
БД менеджмента и PostgreSQL LisAdapter не подключаются.

Шлюз также пересылает сообщения конфигурации тестов между менеджером и LisAdapter.
`TestConfigurationManagerQueue` задаёт очередь менеджера, а
`TestConfigurationAdapterQueue` — основную очередь одного LisAdapter. Менеджер,
шлюз и адаптер используют общий RabbitMQ, virtual host и exchanges.

## REST API

| Метод и путь | Поведение |
| --- | --- |
| `POST /api/v1/connectors` | Применить конфигурацию из `{ idempotencyKey, instrument }` |
| `DELETE /api/v1/connectors/{id}?idempotencyKey=...` | Удалить установленный прибор |
| `POST /api/v1/connectors/{id}/restart?idempotencyKey=...` | Перезапустить коннектор |
| `GET /api/v1/connectors` | Кэш известных статусов |
| `GET /api/v1/connectors/{id}` | Последний статус либо 404 |
| `GET /health/live` | Liveness endpoint |
| `GET /health/ready` | Проверка Redis; не проверяет RabbitMQ или выполнение команды |

Новая команда возвращает `202 Accepted`, повтор из Redis-кэша — `200 OK` с сохранённым
телом. Для POST конфигурации ключ обязателен; для удаления и перезапуска без ключа
создаётся новый. `202` означает принятие команды к обработке, а не запуск прибора.

```json
{
  "idempotencyKey": "a131867b-316d-4f06-a576-f89730021d23",
  "instrument": {
    "consumerInstrumentId": "c2637d04-7c6d-4b26-a290-4ef47bbd1001",
    "profile": "Saphir400",
    "systemName": "LAB-01",
    "analyzerName": "Saphir",
    "transportMode": "Server",
    "hostAddress": "0.0.0.0",
    "port": 20000,
    "exportInterval": "00:00:30"
  }
}
```

В этом REST DTO профиль и TCP-роль передаются строками; общие сообщения Rebus
используют числовые перечисления. `Server` — хост слушает локальный адрес,
`Client` — устанавливает подключение к адресу прибора. Параметры ASTM, кодировка,
совместимость и маппинг тестов не входят в `InstrumentConfigurationDto`.

## Повторы и статусы

Redis хранит HTTP-ответы по `idempotencyKey` 24 часа. Кэш не сравнивает содержимое
повторного запроса: ключ следует сохранять для повтора одной операции и менять для
новой. Конкурентные HTTP-запросы могут отправить команду повторно.

ConnectorHost независимо хранит идентичность и завершение команды в долговечном
журнале. Один ключ для разных команд или содержимого вызывает конфликт на хосте.
Адаптер пока не предоставляет отдельного REST-результата выполнения команды.

`InstrumentStatusCache` находится в памяти процесса и заполняется из `HostStatusReport`.
После перезапуска он пуст до получения отчёта. В нём нет TTL и удаления записей,
отсутствующих в новом отчёте; список отражает последние известные данные. Поле
`LastHeartbeat` в отчётах хоста сейчас содержит время последней активности транспорта
прибора, а не время получения heartbeat самим адаптером.

## Настройки и запуск

Все ключи ниже находятся в секции `ConnectionManagerAdapter`:

| Ключ | Назначение |
| --- | --- |
| `ApiKey` | Заголовок `X-API-Key`; пустое значение отключает проверку |
| `RabbitMQConnection` | Брокер, virtual host, exchanges и входящая очередь адаптера |
| `ConnectorHostQueue` | Очередь назначения команд; по умолчанию `lim.connector-host` |
| `TestConfigurationManagerQueue` | Очередь запросов менеджера, по умолчанию `lim.management.tests` |
| `TestConfigurationAdapterQueue` | Очередь ответов одного LisAdapter, по умолчанию `lim.lis-adapter` |
| `TargetHostId` | ID хоста; `*` предназначен для окружения с одним хостом |
| `Redis:ConnectionString` | Redis для кэша HTTP-ответов |

```powershell
dotnet run --project src/LIM.ConnectionManagerAdapter --urls http://localhost:5090
```

При использовании корневого Compose задайте его пароль Redis и параметры RabbitMQ:
значения `appsettings.json` не совпадают с тестовыми паролями и virtual host Compose.
Одна конфигурация адаптера адресует команды одному настроенному хосту. Разным хостам
нужны разные входящие очереди; автоматической маршрутизации по прибору пока нет.

Аутентификация реализована через API key, JWT в этом проекте нет. Пути `/health`
освобождены от проверки ключа. Rate limiting использует счётчик IP в памяти процесса
с пределом 100 запросов в минуту по умолчанию. Контроллер health зависит от Redis
даже для liveness, поэтому endpoint не полностью независим от внешних зависимостей.

Контроллеры, Rebus-обработчики и кэш статусов используют один Autofac-контейнер.
Подписки создаются сервисом жизненного цикла до обработки сообщений. Команды
отправляются непосредственно в очередь хоста с publisher confirms и mandatory
routing. Локального Outbox у этого адаптера нет.

REST, Redis и Rebus используют System.Text.Json; общие настройки и совместимость
описаны в [SharedKernel](../LIM.SharedKernel/README.md#json-и-совместимость-rebus).
