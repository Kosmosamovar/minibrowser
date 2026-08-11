# MiniBrowser — сайты на Russian Trusted CA без установки в Windows

Локальный мини-браузер на **.NET 8 + WebView2** для сайтов, которые используют цепочки сертификации **Минцифры / Russian Trusted CA** (Сбер, Т‑Банк, Госуслуги и др.).

Обычный Chrome/Edge без установки этих корней в систему показывает ошибку сертификата.  
Этот проект открывает такие сайты **без записи сертификатов в Windows store**.

## Возможности

- читает `*.cer` только в память процесса;
- **не** устанавливает CA в хранилище Windows;
- прямая HTTPS-навигация (реальный origin сайта);
- при ошибке TLS на allowlist-доменах принимает сертификат через `ServerCertificateErrorDetected`;
- блокирует навигацию на домены вне allowlist.

## Требования

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (обычно уже есть вместе с Microsoft Edge)

## Быстрый старт

```powershell
git clone https://github.com/Kosmosamovar/minibrowser.git
cd minibrowser
dotnet run --project .\MiniBrowser\MiniBrowser.csproj
```

Release-сборка:

```powershell
dotnet build .\MiniBrowser\MiniBrowser.csproj -c Release
.\MiniBrowser\bin\Release\net8.0-windows\MiniBrowser.exe
```

## Структура репозитория

| Путь | Описание |
|------|----------|
| `MiniBrowser/` | мини-браузер (WinForms + WebView2) |
| `MiniBrowser.Tests/` | unit-тесты |
| `CertManagerApp/` | GUI-менеджер сертификатов (опционально) |
| `*.cer` | локальные CA (Russian Trusted / Минцифры) |
| `cert-map.json` | карта доменов → файлов CA |
| `manage-cert.ps1` | install/remove CA в CurrentUser store (для обычного браузера) |

## Allowlist (по умолчанию)

- `sberbank.ru` / `sberbank.com`
- `tinkoff.ru` / `tbank.ru`
- `alfabank.ru`, `vtb.ru`
- `gosuslugi.ru`
- `cbr.ru` / `bankofrussia.ru`
- `mos.ru`, `nalog.gov.ru`

Список задаётся в `MiniBrowser/Program.cs` (`_trustedDomains`).

## Как это работает

1. WebView2 открывает `https://www.sberbank.ru/...` напрямую (без локального HTTP-прокси).
2. Если системный store не доверяет цепочке, срабатывает `ServerCertificateErrorDetected`.
3. Для allowlist-хостов приложение отвечает `AlwaysAllow` **только в сессии WebView2**.
4. В Windows Root/CA store ничего не пишется.

Профиль WebView2: `%LocalAppData%\MiniBrowser\WebView2`

> Ранее использовался прокси `http://127.0.0.1:18080/proxy?target=...`, но он ломал origin/cookies/CORS и антибот TSPD. Сейчас — только прямая навигация.

## Опционально: поставить CA в Windows

Если нужны те же сайты в обычном Chrome/Edge:

```powershell
powershell -ExecutionPolicy Bypass -File .\manage-cert.ps1 -Action install
powershell -ExecutionPolicy Bypass -File .\manage-cert.ps1 -Action remove
```

Учтите: это расширяет доверие **всех** приложений пользователя Windows.  
Для изоляции предпочтителен MiniBrowser.

## Тесты

```powershell
dotnet test .\MiniBrowser.Tests\MiniBrowser.Tests.csproj
```

## Ограничения

- это не полноценная замена Chrome;
- сложные SPA / WebSocket / anti-bot / fingerprint могут вести себя иначе;
- `AlwaysAllow` действует в профиле приложения, не в системном store;
- сообщения вроде `chrome-extension://invalid`, `burp`, `:8888` обычно связаны с окружением машины (расширения/локальные proxy), а не с ядром MiniBrowser.

## Лицензия

Проект для личного/учебного использования. Сертификаты `*.cer` — публичные CA-сертификаты Минцифры / Russian Trusted Sub CA.
