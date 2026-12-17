# CustomChannel

> **Статус:** структурный скелетон. Бизнес-логики, кода и запускаемого приложения пока нет.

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
  CustomChannel.Infrastructure/  # реализации портов: Pub/Sub, PostgreSQL, Cloud Storage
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

Тестовые проекты пока пустые и не имеют ссылок на другие проекты.

## Локальные настройки и GCP credentials

Шаблон настроек: `src/CustomChannel.Worker/appsettings.json`. В нём только пустые значения
(GCP Project ID, Pub/Sub Topic/Subscription ID, Cloud Storage bucket, строка подключения PostgreSQL).
**Реальные значения в этот файл не вписывайте.**

Позже задавайте их так:

- **Локальные значения:** `appsettings.Development.json` рядом с `appsettings.json`
  (Generic Host загружает его, только если задано `DOTNET_ENVIRONMENT=Development`).
  Файл исключён через `.gitignore`.
- **Переменные окружения:** например `PubSub__ProjectId`, `PubSub__SubscriptionId`,
  `ConnectionStrings__PostgreSql`. Они перекрывают значения из JSON-файлов.
  Файлы `.env` игнорируются Git; при необходимости можно добавить `.env.example` без секретов.
- **GCP credentials:** локально используйте Application Default Credentials
  (`gcloud auth application-default login`) либо переменную окружения
  `GOOGLE_APPLICATION_CREDENTIALS` с путём к ключу **вне репозитория**. В облаке используйте
  привязанный service account без файла ключа.

Никогда не коммитьте пароли, токены, service account JSON и `.env` с секретами.

## Локальный PostgreSQL

Worker сохраняет каждое полученное сообщение (`message_id`, `text`) в таблицу `received_messages`
через `IReceivedMessageRepository` (Dapper + Npgsql). Схема — `init.sql` в корне репозитория.

### Запуск

Пароль не хранится в репозитории. Задайте его в текущей сессии PowerShell (или в локальном `.env`
рядом с `docker-compose.yml` — файл игнорируется Git) и запустите контейнер из корня репозитория:

```powershell
$env:POSTGRES_PASSWORD = "<ваш-локальный-пароль>"
docker compose up -d postgres
docker compose ps                     # статус контейнера
docker compose logs postgres          # при первом старте в логе видно выполнение 001-init.sql
docker compose exec postgres psql -U customchannel -d customchannel -c "\d received_messages"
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
