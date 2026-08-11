param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('install', 'remove')]
    [string]$Action
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$certFiles = Get-ChildItem -Path $scriptDir -Filter '*.cer' | Sort-Object Name

if (-not $certFiles) {
    throw "No .cer files found in folder: $scriptDir"
}

function Get-StorePath {
    param([string]$StoreName)
    return "Cert:\CurrentUser\$StoreName"
}

$installStores = @('Root', 'CA')
$removeStores = @('Root', 'CA', 'TrustedPeople', 'My')

foreach ($certFile in $certFiles) {
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($certFile.FullName)
    Write-Host "=== $($certFile.Name) ==="
    Write-Host "Subject: $($cert.Subject)"
    Write-Host "Thumbprint: $($cert.Thumbprint)"

    if ($Action -eq 'install') {
        foreach ($storeName in $installStores) {
            $storePath = Get-StorePath $storeName
            $existing = Get-ChildItem -Path $storePath -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }

            if ($existing) {
                Write-Host "Already installed in $storeName"
                continue
            }

            try {
                Import-Certificate -FilePath $certFile.FullName -CertStoreLocation $storePath | Out-Null
                Write-Host "Installed into $storePath"
            }
            catch {
                Write-Warning ("Failed to install into {0}: {1}" -f $storePath, $_.Exception.Message)
            }
        }
    }
    else {
        foreach ($storeName in $removeStores) {
            $storePath = Get-StorePath $storeName
            $existing = Get-ChildItem -Path $storePath -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }

            foreach ($item in $existing) {
                try {
                    Remove-Item -Path $item.PSPath -Force
                    Write-Host "Removed from $storePath"
                }
                catch {
                    Write-Warning ("Failed to remove from {0}: {1}" -f $storePath, $_.Exception.Message)
                }
            }
        }
    }

    Write-Host ''
}

Write-Host 'Done.'
