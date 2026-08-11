# Certificate Manager App

Это простое Windows-приложение на .NET для импорта и удаления сертификатов в доверенное хранилище текущего пользователя.

## Как собрать

```powershell
dotnet build .\CertManagerApp\CertManagerApp.csproj
```

## Как запустить

```powershell
dotnet run --project .\CertManagerApp\CertManagerApp.csproj
```

## Что делает

- находит файлы .cer рядом с приложением;
- импортирует их в CurrentUser\Root и CurrentUser\CA;
- удаляет их оттуда же;
- запускает Chrome.
