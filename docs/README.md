# Документация LIM

Каталог с нормативными спецификациями и руководствами по протоколам обмена.

## Спецификации протоколов

| Файл | Описание |
| --- | --- |
| `nccls-clsi-lis-lis01-a2-specification-for-low-level-protocol-latest-version-of-astm-e1381.pdf` | NCCLS/CLSI LIS01-A2 — спецификация низкоуровневого протокола (ASTM E1381). Определяет формат кадров, handshake ENQ/ACK, передачу записей H/P/O/R/L/EOT и обработку ошибок |
| `nccls-clsi-lis-lis02-a2-specification-for-transferring-information-version-of-astm-e1394.pdf` | NCCLS/CLSI LIS02-A2 — спецификация передачи информации (ASTM E1394). Определяет логическую структуру сообщений LIS01, включая записи H, P, O, R, L и их компоненты |

## Справочники производителей

| Каталог | Описание |
| --- | --- |
| `Manuals/` | Руководства производителей оборудования |

## Протоколы

Спецификации LIS01 и LIS02 используются коннекторами в `LIM.Connector.Protocols.Astm`. Байтовый кодек кадров, автомат состояний LIS01 и обработка ошибок реализованы на основе этих документов.

Подробности о реализации ASTM-протокола см. в [LIM.Connector/README.md](../src/LIM.Connector/README.md) и [LIM.Connector/Protocols/Astm/README.md](../src/LIM.Connector/Protocols/Astm/README.md).
