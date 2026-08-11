# Russian Trusted CA — локальные сертификаты и мини-браузер

В корне лежат сертификаты Минцифры / Russian Trusted Sub CA (`.cer`).

## Два сценария

### 1. Мини-браузер без установки в Windows (рекомендуется, если store трогать не хотите)

```powershell
dotnet run --project .\MiniBrowser\MiniBrowser.csproj
```

- читает `*.cer` только в память процесса;
- **не** пишет сертификаты в Windows;
- открывает allowlist-сайты (Сбер, Т-Банк, Госуслуги и др.) через локальный прокси.

Подробнее: [MiniBrowser/README.md](MiniBrowser/README.md)

### 2. Установка в хранилище текущего пользователя (для обычного Chrome/Edge)

```powershell
powershell -ExecutionPolicy Bypass -File .\manage-cert.ps1 -Action install
powershell -ExecutionPolicy Bypass -File .\manage-cert.ps1 -Action remove
```

## Содержимое

| Файл | Назначение |
|------|------------|
| `russian_trusted_sub_ca.cer` | Russian Trusted Sub CA |
| `russian_trusted_sub_ca_2024.cer` | Russian Trusted Sub CA 2024 |
| `russian_trusted_sub_ca_gost_2025.cer` | НУЦ Минцифры (GOST 2025) |
| `cert-map.json` | карта доменов → файлов CA |
| `manage-cert.ps1` | install/remove в CurrentUser store |
| `MiniBrowser/` | мини-браузер WebView2 |
| `CertManagerApp/` | GUI-менеджер сертификатов |
| `chrome-extension/` | вспомогательное расширение |

## Важно

Установка корней Минцифры в системное хранилище расширяет доверие **всех** приложений Windows.  
Если это нежелательно — используйте только **MiniBrowser**.
