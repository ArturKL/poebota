# Основной тестовый поиск для живых проверок — 2026-12-29

- Статус: ссылка сохранена как основная для тестовых проверок этапа 1.2.
- Лига: `Conquerors of Wraeclast`
- Режим: Instant Buyout Only (`status.option = securable`)
- Категория: Currency; редкость: nonunique
- Цена: до 5 Chaos Orb (`price.option = chaos`, `price.max = 5`)
- Комиссия: до 10 000 золота
- Listed: 1 hour
- Misc-фильтры: `corrupted=false`, `fractured_item=false`, `mirrored=false`, `sanctified=false`
- Статистические фильтры в ссылке отключены.

## Ссылка

```text
https://pathofexile2.com/trade/search/poe2/Conquerors%20of%20Wraeclast/H4sIAAAAAAAACo2S4W6EIBCE32V_mwZEEX2V5nKhiD0SBbtAcxfDuzfYpKetJv1HmG-HITsL-CBD9NAt4OZgnIUOvFYR5duoIRWr7qF7XSA8Zg0dSNtDAYMZg8YsXArojc94D13AqFPxwyoXbdjRC5geOtD3eTTKhJdsf2VlRahgNROQh4-IuiQVFSVvTwnCWsoYLcszgvKKtLxmdXVKUMF4K3jFTwlR1m3FKlHD0bePcglac9q0TfvfCUoEY6JhZXOWgotWUM4YgXQp4FOOUecFTsZCR9OfZy6bBSwQUPb6urnYHGc06ttK3qGri2cn1E06n_tgbK_v2XpTGHpzEbM46Oc0JYSQtEszyNHrVKztOEmAEk147Nyts9Gaj7jWUcmg3x3uCRURtVUPSPm9yXh14q4cYpzDr_hrrDU-ShUi6v5qgp6OmckgOjxz8NKqYAZzrKeU0hebywtpcgMAAA
```

## Где хранится и чем проверяется

- Точная ссылка для тестов лежит в [фикстуре primary-test-search.txt](../../tests/PoEBot.Trade.Http.Tests/Fixtures/primary-test-search.txt).
- Импорт ссылки и разбор её фильтров проверяет тест `TradeLinkImporterTests.Imports_Primary_Test_Search_Fixture`.
- Для профиля приложения под этот поиск использовать политику: валюта лота `chaos`, максимальная цена `5`, максимальная комиссия `10000` золота.

## Ограничения тестового аккаунта

- Аккаунт сайта, под которым создана ссылка, — отдельный тестовый; он не совпадает с аккаунтом, запущенным в игре. Поэтому живой `Travel to Hideout` на этом аккаунте не проверяется; браузерная часть настраивается и проверяется до шага перехода.
- При тесте игрового узла позже нужно проверить и предметы другого размера в сетке/подсказке; эта ссылка сейчас ограничена категорией Currency.
- Учётные данные в репозиторий, документацию и логи не записывались.
