# PeriPulse

PeriPulse — прототип для мониторинга заряда беспроводной периферии в Windows 11. Первый модуль исследует мышь Attack Shark R5 Ultra через USB-приёмник 2,4 ГГц (`373E:0047`). На подключённом приёмнике Windows обнаружила батарейную HID-коллекцию и вернула ответ ожидаемого формата. Показание ещё нужно сверить с фирменным веб-драйвером в тот же момент.

## Запуск

Требуются Windows 11 и .NET 10 SDK. Запускайте команды из корня репозитория в обычном PowerShell.

```powershell
dotnet run --project src/PeriPulse
dotnet run --project src/PeriPulse -- --inspect
```

Первая команда показывает состояние. `--inspect` выводит номера интерфейсов, HID usage и размеры отчётов. Оба режима читают метаданные Windows. Пока заряд не подтверждён, штатный вывод показывает «Нет данных».

Разовая аппаратная диагностика `--probe-battery` посылает служебный запрос. Перед первым запуском ознакомьтесь с [описанием операции и порядком сверки](docs/DEVICE_PROTOCOLS.md#ручная-проверка-в-windows-11).

## Тесты

```powershell
dotnet build src/PeriPulse -c Release -warnaserror
dotnet test tests/PeriPulse.Tests -c Release -warnaserror
```

Тесты подменяют HID-транспорт и работают без подключённой мыши. При первом запуске `dotnet test` скачивает MSTest с NuGet.

## Документация

- [Архитектура](docs/ARCHITECTURE.md)
- [Протокол, наблюдения Windows и проверка на мыши](docs/DEVICE_PROTOCOLS.md)
- [Порядок развития](docs/ROADMAP.md)
