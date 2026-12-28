# Переход браузерного адаптера на Chrome — 2026-12-29

- Ветка: `feature/stage-1.2-chrome-browser`
- Основание: `main` после слияния `feature/stage-1.2-hideout-verification` (коммит `fb69954`)
- Статус: адаптер переключён на Chrome, запуск проверен; вход на сайт и живой переход не подтверждены

## Что изменено

- `EdgeTravelBrowser` / `EdgeTravelBrowserOptions` заменены на `ChromeTravelBrowser` / `ChromeTravelBrowserOptions`; Playwright запускает канал `chrome`, настройка исполняемого файла — `ChromeExecutablePath`.
- Управляемый профиль теперь хранится в `{Storage:DataDirectory}/chrome-profiles/{accountId:N}`. Старый каталог `browser-profiles` с данными Edge не используется.
- В `Program.cs` перед запуском Playwright создаётся `{Storage:DataDirectory}/tmp`, а для процесса приложения задаются `TEMP`, `TMP` и `TMPDIR`. Причина: в логе пользователя Playwright падал с `EPERM: operation not permitted, mkdtemp 'C:\Users\artur\AppData\Local\Temp\playwright-artifacts-XXXXXX'`.
- Тексты панели и сообщения об ошибках переведены с Edge на Chrome.
- В параметрах запуска включён `ChromiumSandbox = true`: Playwright по умолчанию запускает Chromium с `--no-sandbox`, из-за чего Chrome показывает предупреждение об неподдерживаемом флаге. После изменения в командной строке управляемого Chrome флага `--no-sandbox` нет.
- Автоопрос при старте приложения по умолчанию выключен; ручная синхронизация остаётся доступной, включение автоопроса — кнопкой «Запустить автоопрос».
- Если управляемый профиль уже открыт другим экземпляром Chrome, Playwright может вернуть `TargetClosedException`; адаптер классифицирует это как `ProfileLocked`. Перед открытием профиля из панели нужно закрыть все окна Chrome, использующие этот управляемый профиль.

## Профиль Chrome пользователя

Профиль «poebota», созданный пользователем через Chrome, находится внутри стандартного каталога `C:\Users\artur\AppData\Local\Google\Chrome\User Data` (`Profile 1`). Playwright не может надёжно запустить стандартный каталог Chrome с remote debugging; копирование или извлечение cookies профиля не выполнялось. Приложение использует отдельный управляемый профиль Chrome. Для входа в него нужен ручной вход пользователя; это не тот же профиль, что «poebota».

## Тестовая ссылка

Основная тестовая ссылка сохранена в [фикстуре](../../tests/PoEBot.Trade.Http.Tests/Fixtures/primary-test-search.txt) и описана в [документе о тестовом поиске](stage-1.2-primary-test-search.md). В локальной `.data/live` БД профиль `Primary Test Search` переведён на эту ссылку: `chaos`, максимальная цена 5, комиссия 10 000, интервал 10 с (5 с приводили к HTTP 429). Первый polling после сброса baseline прошёл, baseline собран из 25 лотов; последующие опросы выполняются. Тестовый аккаунт сайта отличается от аккаунта в игре, поэтому живой `Travel to Hideout` с ним не проверяется.

## Sandbox и Cloudflare

- До включения `ChromiumSandbox` Chrome показывал предупреждение `You are using an unsupported command-line flag: --no-sandbox`; после включения флага в командной строке нет, предупреждение должно исчезнуть.
- Cloudflare Turnstile не обходится автоматизацией. Даже при корректном запуске пользователь должен пройти проверку вручную.
- Если в Playwright-управляемом Chrome Turnstile всё равно не пропускает после нажатия «Verify you are human», безопасный обходной путь без копирования cookies: закрыть панель, запустить обычный Chrome с управляемым профилем, войти тестовым аккаунтом и пройти проверку вручную, полностью закрыть окна Chrome, затем снова запустить панель. Команда для ручного входа:

```powershell
& "C:\Program Files\Google\Chrome\Application\chrome.exe" `
  --user-data-dir="C:\Users\artur\code\poebot\poebota\.data\live\chrome-profiles\00000000000000000000000000000002" `
  --no-first-run --no-default-browser-check "https://pathofexile2.com/trade/"
```

Этот сценарий входа ещё требует ручной проверки пользователем; факт успешного входа и авторизованного `fetch` не подтверждён.

## Проверка и ограничения

- Сборка и тесты: 91 тест в 7 проектах, все проходят.
- Запуск `ChromeTravelBrowser.OpenAsync` с управляемым профилем вернул `LoginRequired` и не дал `EPERM`.
- До исправления sandbox при открытии торгового сайта в управляемом Chrome Cloudflare показывал `Just a moment...`; за 40 секунд автоматическая проверка не завершилась. Автоматический обход Cloudflare не применялся. После включения sandbox требуется повторная ручная проверка.
- Автоматический вход, получение авторизованного `fetch` и живой `Travel to Hideout` в этом профиле не подтверждены.
- Учётные данные тестового аккаунта в репозиторий, документацию и логи не записывались.
