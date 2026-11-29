# Карта архітектури

Це початкова карта. Під час ЛР 1 доповніть її власним трасуванням запиту,
конкретними файлами та спостереженнями з DevTools і журналу PostgreSQL.

## Компоненти

| Компонент | Розташування | Відповідальність |
|---|---|---|
| Browser client | `src/SecureLab.Api/Client/` | Надсилає HTTP-запити, безпечно показує відповідь через DOM API |
| Presentation | `Presentation/` | Описує endpoints, читає зовнішні параметри, формує HTTP-відповідь |
| Application | `Application/` | Виконує сценарій отримання списку або деталей інциденту |
| Data | `Data/` | Відображає C#-сутності на PostgreSQL через EF Core/Npgsql |
| PostgreSQL | `infra/compose.yaml` | Зберігає навчальні дані у локальному контейнері |

## Підготовлений наскрізний маршрут

```text
submit/click у Client/app.js
  → GET /api/incidents або GET /api/incidents/{id}
  → Presentation/Endpoints/IncidentEndpoints.cs
  → Application/Incidents/IncidentQueries.cs
  → Data/SecureLabDbContext.cs
  → PostgreSQL
  → response DTO у Presentation/Contracts/
  → JSON
  → textContent/createTextNode у Client/app.js
```

## Маршрут підсумку за severity

```text
кнопка #summary-button у Client/index.html
  → loadSeveritySummary у Client/app.js
  → GET /api/incidents/severity-summary
  → IncidentEndpoints.GetSeveritySummaryAsync
  → IncidentQueries.GetSeveritySummaryAsync
  → SecureLabDbContext.Incidents / таблиця incidents
  → IncidentSeveritySummaryResponse (JSON)
  → textContent у списку #summary-list
```

Контракт: повертаються всі рівні severity (відсутній має `count: 0`) у порядку
критичності Low, Medium, High, Critical. Відповідь містить лише `severity` і `count`.

## Межі довіри

Доповніть таблицю щонайменше трьома конкретними спостереженнями.

| Межа | Чому даним ще не можна довіряти | Де перевіряємо або обмежуємо |
|---|---|---|
| Користувач → Browser client | Користувач контролює введення | `<select>` обмежує лише UI і не є серверним контролем |
| Browser client → API | Клієнт і HTTP-запит можна змінити поза UI | Обмеження маршруту `{id:guid}`, 404 для відсутнього ресурсу, `Enum.TryParse` та `Enum.IsDefined` для `status` |
| PostgreSQL → API → DOM | У БД може зберігатися раніше введений недовірений текст | Response DTO без `OwnerUserId` та email, фільтр внутрішніх коментарів, `textContent` і `createTextNode` |

## Конфігураційні входи

- `global.json` — версія .NET SDK;
- `src/SecureLab.Api/appsettings*.json` — режим міграцій і локальний connection string;
- `infra/compose.yaml` — версія PostgreSQL, порт і локальні навчальні облікові дані;
- змінна середовища `ConnectionStrings__SecureLab` — безпечний спосіб перевизначити connection string поза репозиторієм.

## Повернення до відомого seed-стану

Зупинити API та виконати
`dotnet run --project src/SecureLab.Api -- --reset-database`
(лише для локальної навчальної БД у Development).
