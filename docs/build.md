# Как сделано, сборка и структура

[На главную](../README.md) · [Установка и работа со списком](guide.md) · [CHANGELOG.md](../CHANGELOG.md).

## Как сделано

Код, тесты и проверки написаны ИИ-агентами под руководством автора проекта: он ставил задачи, принимал решения и проверял
результат. В работе участвовали Claude (Anthropic), Codex (OpenAI), DeepSeek, Grok (xAI), GLM (Z.ai), на отдельных шагах —
Claude Fable и GPT-6 Luna; независимый аудит каждого существенного изменения выполняет модель, отличная от автора. Авторами
коммитов выгрузки указаны все модели-участники выпуска: автор коммита — модель-реализатор, остальные — соавторы
(`Co-Authored-By`).

## Сборка

Нужен .NET SDK 10. Результат — в `dist/<платформа>[-light]/`, ничего не устанавливается.

```bash
./build.sh                       # Linux: автономный вариант для этой системы
./build.sh --light --test        # лёгкий вариант, перед сборкой — тесты
./build.sh --runtime win-x64     # сборка для другой платформы
```

```powershell
.\build.ps1                      # Windows: автономный вариант win-x64
.\build.ps1 -Light -Test         # лёгкий вариант, перед сборкой — тесты
.\build.ps1 -Runtime linux-x64   # сборка для другой платформы
```

То же вручную: `dotnet publish src/StartManager/StartManager.csproj -c Release -r <rid> --self-contained
-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true` (для лёгкого варианта `--no-self-contained`:
форму `--self-contained false` SDK 10.0.1xx понимает как автономную сборку).

Тесты: `dotnet test src/StartManager.Tests -c Release` и `dotnet test src/StartManager.UiTests -c Release` (headless).
На Windows `src/Test.ps1` дополнительно считает покрытие ядра (порог 90 % строк и ветвей). CI
`.github/workflows/build.yml` собирает и проверяет проект на Windows и Linux, а также собирает автономный
однофайловый вариант (`build.ps1`/`build.sh`) и проверяет его вывод `--version`; готовые файлы не публикуются.

## Структура

| Путь | Содержимое |
| --- | --- |
| `src/StartManager` | приложение Avalonia: окна, диалоги, запуск |
| `src/StartManager.Core` | ядро без UI: списки `.v8i`, профиль, платформы, запуск, журнал |
| `src/StartManager.Tests` | тесты xUnit |
| `src/StartManager.UiTests` | headless-тесты интерфейса |
| `docs/` | подробное руководство пользователя |

## Лицензия

БазоНавигатор распространяется по лицензии MIT — см. [LICENSE](../LICENSE). Лицензии сторонних компонентов
(Avalonia, .NET и других) — в [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt).
