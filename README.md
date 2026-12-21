# CustomChannel

> **Статус:** HTTP API запуска кампании: tracking в PostgreSQL → настройки канала из Internal API
> (**демо-заглушка**, настоящего клиента нет) → публикация запроса AudienceExport в Pub/Sub. Интеграционные тесты
> на PostgreSQL и Pub/Sub Emulator. Ответы AudienceExport / Notification Service и статус `Finished` не реализованы.

Решение на .NET 10 (LTS), построенное по Onion Architecture.

## Структура каталогов

```
CustomChannel.slnx
Directory.Build.props        # общие настройки сборки (net10.0, Nullable, ImplicitUsings)
.editorconfig
.gitignore
src/
  CustomChannel.Domain/          # ядро: сущности, доменные правила
  CustomChannel.Application/     # сценарии использования, интерфейсы (порты)
  CustomChannel.Infrastructure.PostgreSql/   # Dapper + Npgsql: репозитории campaign_tracking, webhook_settings
  CustomChannel.Infrastructure.MonolithApi/  # Internal API монолита (сейчас только демо-заглушка)
  CustomChannel.Infrastructure.PubSub/       # Google Pub/Sub: publisher AudienceExport
  CustomChannel.Worker/          # точка входа, composition root, appsettings.json
tests/
  CustomChannel.UnitTests/
  CustomChannel.IntegrationTests/
```

## Слои Onion Architecture

Зависимости направлены только внутрь:

```
Worker ──► Infrastructure ──► Application ──► Domain
   └──────────────────────────►┘
```

| Слой | Назначение | Ссылается на |
|------|-----------|--------------|
| **Domain** | Центр архитектуры: сущности, value objects, доменные правила. Не зависит ни от чего. | — |
| **Application** | Сценарии использования и интерфейсы, которые нужны приложению от внешнего мира. | Domain |
| **Infrastructure** | Конкретные реализации интерфейсов: работа с Pub/Sub, PostgreSQL, Cloud Storage. | Application, Domain |
| **Worker** | Внешний слой: запуск процесса, конфигурация и сборка зависимостей (DI). | Application, Infrastructure |

`CustomChannel.Infrastructure.PubSub` — отдельный адаптер Google Pub/Sub: только публикация запросов в AudienceExport.
Входящие сообщения Pub/Sub приложение не читает.
`CustomChannel.Worker` — ASP.NET Core host: HTTP API и composition root.

## HTTP API: запуск кампании

`POST /api/campaigns/start` (локально `http://localhost:5080`, профиль `CustomChannel.Worker`):

```json
{
  "tenantId": "8f6a1c2e-1d3b-4c5a-9e7f-0a1b2c3d4e5f",
  "campaignId": "3c2b1a09-8f7e-4d6c-5b4a-392817161514",
  "targetedAudienceName": "Loyal customers",
  "campaignCreationDate": "2026-12-01T10:30:00+00:00",
  "userCount": 1500
}
```

| Ответ | Что подтверждает |
|---|---|
| `202 Accepted` (`outcome: Started` / `Restarted`) | Новая кампания или повтор после `Failed`: запись `InProgress`, настройки сохранены в `webhook_settings`, запрос AudienceExport принят брокером Pub/Sub. AudienceExport работу ещё не завершил |
| `200 OK` (`outcome: AlreadyInProgress`) | Кампания уже обрабатывается; ничего не запущено и не изменено |
| `409 Conflict` (`code: campaign_already_finished`) | Кампания в статусе `Finished`; ничего не изменено |
| `400` | Запрос невалиден (ValidationProblem), ничего не сохранено |
| `422` / `500` (`code` в ProblemDetails) | Шаг упал (ожидаемая / неожиданная ошибка); выполнена компенсация: локально `Failed` + запрос `Failed` в монолит (best effort). Повторный запрос перезапускает кампанию |

Поток (`StartCampaignCommandHandler`, шаги — явные методы):
1. `campaign_tracking`: атомарный upsert — нет записи → `InProgress`; `Failed` → снова `InProgress` с данными запроса;
   `InProgress` / `Finished` → без изменений.
2. Internal API (`IMonolithApiClient`, сейчас `StubMonolithApiClient`) → настройки канала → upsert в `webhook_settings`.
3. Публикация `AudienceExportRequestMessage` в `PubSub:AudienceExportTopicId`.

Ошибка шага → компенсация в handler: `MarkFailedAsync` (локально) и `SetCampaignFailedAsync` (монолит);
ошибки компенсации логируются отдельно, клиенту возвращается исходная ошибка шага.

## Тесты

`tests/CustomChannel.IntegrationTests` — NUnit + `WebApplicationFactory<Program>` + Testcontainers:
PostgreSQL (`postgres:17`, схема из `init.sql`) и Pub/Sub Emulator (`google-cloud-cli:595.0.0-emulators`).
Нужен запущенный Docker; Google Cloud и production-ресурсы не используются.

Контейнеры общие на весь запуск, тесты выполняются параллельно (`Parallelization.cs`). Изоляция по данным:
новые GUID в PostgreSQL, своя `CustomChannelApiFactory` на тест и свой topic `audience-export-{guid}` + subscription
(`AudienceExportTopicProbe`), ID которого передаётся приложению в `PubSub:AudienceExportTopicId`. Общего topic нет:
одна subscription не изолирует тесты, на общем topic каждая subscription получает копии чужих сообщений.

```powershell
dotnet test CustomChannel.slnx
```

## Локальные настройки и GCP credentials

Шаблон настроек: `src/CustomChannel.Worker/appsettings.json`. В нём нет секретов:
задан только `PubSub:ProjectId`, остальное пусто (`PubSub:AudienceExportTopicId`, `PubSub:EmulatorHost`,
Cloud Storage bucket, строка подключения PostgreSQL).
**Реальные значения в этот файл не вписывайте.**

Позже задавайте их так:

- **Локальные значения:** `appsettings.Development.json` рядом с `appsettings.json`
  (Generic Host загружает его, только если задано `DOTNET_ENVIRONMENT=Development`).
  Файл исключён через `.gitignore`.
- **Переменные окружения:** например `PubSub__ProjectId`, `PubSub__AudienceExportTopicId`,
  `ConnectionStrings__PostgreSql`. Они перекрывают значения из JSON-файлов.
  Файлы `.env` игнорируются Git; при необходимости можно добавить `.env.example` без секретов.
- **GCP credentials:** локально используйте Application Default Credentials
  (`gcloud auth application-default login`) либо переменную окружения
  `GOOGLE_APPLICATION_CREDENTIALS` с путём к ключу **вне репозитория**. В облаке используйте
  привязанный service account без файла ключа.

Никогда не коммитьте пароли, токены, service account JSON и `.env` с секретами.

## Локальный PostgreSQL

Таблицы (схема — `init.sql` в корне репозитория, доступ — Dapper + Npgsql):

- `campaign_tracking` — кампании, запущенные монолитом; `UNIQUE (tenant_id, campaign_id)`,
  статусы `InProgress` / `Failed` / `Finished`.
- `webhook_settings` — настройки канала из Internal API (ChannelId, bucket, webhook URL); `UNIQUE (tenant_id, campaign_id)`,
  внешний ключ на `campaign_tracking`.

### Запуск

Пароль не хранится в репозитории. Задайте его в текущей сессии PowerShell (или в локальном `.env`
рядом с `docker-compose.yml` — файл игнорируется Git) и запустите контейнер из корня репозитория:

```powershell
$env:POSTGRES_PASSWORD = "<ваш-локальный-пароль>"
docker compose up -d postgres
docker compose ps                     # статус контейнера
docker compose logs postgres          # при первом старте в логе видно выполнение 001-init.sql
docker compose exec postgres psql -U customchannel -d customchannel -c "\d campaign_tracking"
```

Если volume был создан раньше, новых таблиц и статуса `Finished` в нём нет: пересоздайте БД (ниже)
или выполните `init.sql` вручную — он идемпотентен (`CREATE TABLE IF NOT EXISTS`, пересоздание CHECK-ограничения
статуса) и данные не удаляет:

```powershell
Get-Content init.sql | docker compose exec -T postgres psql -U customchannel -d customchannel
```

### Когда применяется `init.sql`

`init.sql` смонтирован в `/docker-entrypoint-initdb.d`. Образ postgres выполняет такие скрипты
**только при инициализации пустого data volume** (`postgres-data`). При последующих `up`/рестартах
скрипт не запускается, и изменения в `init.sql` к существующей БД не применяются.

Чтобы пересоздать локальную БД и заново применить `init.sql`:

```powershell
docker compose down -v                # ВНИМАНИЕ: удаляет volume postgres-data и ВСЕ локальные данные БД
docker compose up -d postgres
```

### Строка подключения

Ключ `ConnectionStrings:PostgreSql` (переменная окружения `ConnectionStrings__PostgreSql`).
Проверяется при старте host: если пусто — приложение не запустится и назовёт ключ.

- Приложение запущено из IDE (Debug) на хосте — `Host=localhost`:
  `Host=localhost;Port=5432;Database=customchannel;Username=customchannel;Password=<ваш-локальный-пароль>`
  Укажите её в `appsettings.Development.json` (не коммитится) или в переменной окружения.
- Приложение запущено внутри того же Compose — hostname = имя сервиса `postgres`:
  `Host=postgres;Port=5432;Database=customchannel;Username=customchannel;Password=...`

## Локальный Pub/Sub Emulator

Если задан `PubSub:EmulatorHost`, все Pub/Sub-клиенты подключаются только к эмулятору (без credentials)
и никогда — к Google Cloud. В `appsettings.Development.json`: `"EmulatorHost": "localhost:8085"`,
`"AudienceExportTopicId": "audience-export-requests"`. В `appsettings.json` (шаблон) оба значения пустые:
имя production-topic не определено.

Эмулятор хранит данные в памяти: после каждого старта topic нужно создать заново (REST API эмулятора).
Для просмотра опубликованных сообщений создайте подписку и вытяните сообщения:

```powershell
docker compose up -d pubsub-emulator
$project = "customchannel-lab"   # PubSub:ProjectId из appsettings.Development.json
Invoke-RestMethod -Method Put "http://localhost:8085/v1/projects/$project/topics/audience-export-requests"
Invoke-RestMethod -Method Put "http://localhost:8085/v1/projects/$project/subscriptions/audience-export-debug" `
  -ContentType "application/json" -Body (@{ topic = "projects/$project/topics/audience-export-requests" } | ConvertTo-Json)

# после POST /api/campaigns/start:
$pulled = Invoke-RestMethod -Method Post "http://localhost:8085/v1/projects/$project/subscriptions/audience-export-debug:pull" `
  -ContentType "application/json" -Body '{"maxMessages":10}'
$pulled.receivedMessages | ForEach-Object { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($_.message.data)) }
```

Без запущенного эмулятора или topic шаг 3 падает: кампания становится `Failed`, ответ `500 audience_export_publish_failed`.

## Internal API монолита — демо-заглушка

`StubMonolithApiClient` (регистрируется явно `AddMonolithApiStub` в `Program.cs`) **не обращается к монолиту**:
возвращает одинаковые настройки канала для всех кампаний (секция `MonolithApiStub`, значения по умолчанию в коде)
и только пишет в лог запрос «установить Failed». Это не production-интеграция.
