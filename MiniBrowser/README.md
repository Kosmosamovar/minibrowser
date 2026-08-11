# Mini Browser — сайты на Russian Trusted CA без установки в Windows

Локальный мини-браузер на **.NET 8 + WebView2**.

## Задача

Некоторые сайты в РФ используют цепочки **Минцифры / Russian Trusted CA**.
Обычный Chrome/Edge без установки этих корней показывает ошибку сертификата.

Этот браузер:

1. Читает `*.cer` из корня проекта **только в память процесса**.
2. **Не устанавливает** сертификаты в Windows store.
3. Открывает сайты **напрямую по HTTPS** (реальный origin: `https://www.sberbank.ru/...`).
4. При ошибке TLS на allowlist-доменах принимает сертификат через `ServerCertificateErrorDetected` (`AlwaysAllow` в сессии WebView2).
5. Блокирует навигацию на домены вне allowlist.

## Почему не HTTP-прокси

Прокси вида `http://127.0.0.1:18080/proxy?target=...` ломает:

- origin / cookies / CORS;
- антибот TSPD Сбера;
- абсолютные пути вроде `/TSPD/...`.

Поэтому используется **прямая** навигация WebView2.

## Запуск

Нужен WebView2 Runtime (обычно уже есть с Edge).

```powershell
dotnet run --project .\MiniBrowser\MiniBrowser.csproj
```

Release:

```powershell
dotnet build .\MiniBrowser\MiniBrowser.csproj -c Release
.\MiniBrowser\bin\Release\net8.0-windows\MiniBrowser.exe
```

## Allowlist

sberbank.ru, tinkoff.ru/tbank.ru, alfabank.ru, vtb.ru, gosuslugi.ru, cbr.ru, mos.ru, nalog.gov.ru и др.

## Ограничения

- Не полноценный Chrome: часть anti-bot / fingerprint всё ещё может мешать.
- `AlwaysAllow` действует в рамках профиля WebView2 (`%LocalAppData%\MiniBrowser\WebView2`), не в системном store.
- Сообщения `chrome-extension://invalid`, `burp`, `:8888` — от окружения/расширений/прокси на машине, не от логики MiniBrowser.

## Тесты

```powershell
dotnet test .\MiniBrowser.Tests\MiniBrowser.Tests.csproj
```
