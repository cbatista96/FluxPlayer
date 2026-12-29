# Publicar FluxPlayer / Publishing FluxPlayer

Esta guía reúne el proceso completo. No publiques, no crees etiquetas y no envíes nada a Microsoft Store sin una petición explícita del propietario.

This guide is the complete publication process. Do not publish, create tags, or submit to the Microsoft Store unless the owner explicitly asks.

Versión actual del código / Current source version: `FluxPlayer/FluxPlayer.csproj` (`<Version>`). La última publicación pública es [1.5.0](https://github.com/cbatista96/FluxPlayer/releases/tag/v1.5.0).

## Antes de publicar / Before publishing

1. La prueba manual con sonido tiene que estar hecha. Las pruebas automáticas no oyen el altavoz ni miden la sincronía en la pantalla.
2. Compila y prueba:

```powershell
dotnet restore FluxPlayer.sln -p:Platform=x64
dotnet build FluxPlayer.sln -c Release -p:Platform=x64 -warnaserror
dotnet run --project FluxPlayer.Tests/FluxPlayer.Tests.csproj -c Release -- --managed-only
dotnet run --project FluxPlayer.Tests/FluxPlayer.Tests.csproj -c Release
```

3. Elige el número de versión. Un arreglo sube el tercer número (`1.4.0` → `1.4.1`). Funciones nuevas que no rompen lo anterior suben el segundo (`1.4.0` → `1.5.0`).
4. Cambia `<Version>` en `FluxPlayer/FluxPlayer.csproj`. El instalador, el ZIP, el MSIX y las notas toman ese número, o el que pases a los scripts.
5. Actualiza `CHANGELOG.md` y `CHANGELOG.en.md`. Mueve lo de `[Sin publicar]` / `[Unreleased]` a la versión nueva, con fecha.
6. Crea `docs/releases/<versión>/release-notes.es.md` y `docs/releases/<versión>/release-notes.en.md`. Incluye destacados, añadidos, cambios, arreglos y capturas. Añade la versión a la tabla de [RELEASE_NOTES.md](RELEASE_NOTES.md).
7. Actualiza los enlaces de descarga en `README.md` y `README.es.md`.
8. Las notas públicas van en inglés primero y español debajo. Los comentarios de código y la documentación técnica siguen en inglés.

## Paquete local para GitHub / Local GitHub package

Hace falta .NET SDK 10.0.402 (ver `global.json`) e Inno Setup 6 o 7 para el instalador. Si `pwsh` no está instalado, usa Windows PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Release.ps1 -OutputDirectory artifacts/releases/<versión> -BuildInstaller
```

El script publica una carpeta autocontenida `win-x64`, quita el runtime x86 de LibVLC, genera:

- `FluxPlayerSetup-<versión>-x64.exe`
- `FluxPlayer-<versión>-portable-x64.zip`
- `SHA256SUMS.txt`
- `release-manifest.json`

y se detiene si falta `FluxPlayer.exe`, el runtime de .NET, LibVLC, `libfluxdsp_plugin.dll` o `libfluxsub_plugin.dll`. El directorio de salida tiene que ser nuevo: el script no pisa artefactos anteriores.

También recoge el código fuente de VLC que exige la licencia, cuando se vaya a publicar:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Get-VlcSource.ps1 -OutputDirectory artifacts/releases/<versión>
```

Comprueba las sumas antes de subir nada:

```powershell
Get-Content artifacts/releases/<versión>/SHA256SUMS.txt
Get-FileHash .\artifacts\releases\<versión>\FluxPlayerSetup-<versión>-x64.exe -Algorithm SHA256
```

El instalador actual de GitHub no está firmado. Windows puede avisar. No pidas desactivar SmartScreen. La política de firma está en [CODE_SIGNING.md](CODE_SIGNING.md).

## Publicar en GitHub / Publish on GitHub

Solo cuando el propietario lo pida:

1. El commit de la versión tiene que estar en `main` y las pruebas de CI en verde.
2. Crea la etiqueta `v<versión>` sobre ese commit. No muevas ni reutilices una etiqueta ya publicada.
3. Crea un borrador en GitHub Releases, o ejecuta el flujo manual [`.github/workflows/release.yml`](../.github/workflows/release.yml) con `publish_draft` activado. El flujo exige las dos notas de `docs/releases/<versión>/`.
4. Adjunta el instalador, el ZIP, `SHA256SUMS.txt` y los archivos de fuente de VLC **antes** de publicar el borrador.
5. El cuerpo de la release es inglés y después español, con el mismo texto que las notas de `docs/releases/<versión>/`.
6. Publica el borrador y comprueba que [la última versión](https://github.com/cbatista96/FluxPlayer/releases/latest) ofrece los archivos nuevos.

No subas `artifacts/`, registros, perfiles locales ni el informe de auditoría.

## Microsoft Store

La Store usa MSIX. Microsoft firma el paquete público después de la certificación. El instalador de GitHub tiene su propia firma, independiente.

1. En [Partner Center](https://partner.microsoft.com/dashboard) reserva el nombre y copia **exactamente** Package/Identity/Name, Package/Identity/Publisher y Package/Properties/PublisherDisplayName.
2. Genera primero el paquete de GitHub, luego el MSIX de la Store con esa identidad. No uses `-Preview` para un envío real: esa identidad es solo de desarrollo.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Release.ps1 -OutputDirectory artifacts/store-candidate -BuildInstaller
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Store.ps1 -ReleaseDirectory artifacts/store-candidate -IdentityName <PackageIdentityName> -Publisher <Publisher> -PublisherDisplayName <PublisherDisplayName>
```

3. Pasa [Windows App Certification Kit](https://learn.microsoft.com/windows/uwp/debug-test-perf/windows-app-certification-kit) sobre el MSIX final. En una máquina limpia, prueba instalar, actualizar, abrir, asociar un archivo, reproducir, guardar ajustes y desinstalar.
4. Sube el MSIX y prepara la ficha en inglés y español con el texto y las capturas de [MICROSOFT_STORE.md](MICROSOFT_STORE.md). La política de privacidad es [PRIVACY.md](PRIVACY.md).
5. Explica `runFullTrust`: FluxPlayer es un reproductor de escritorio WPF con LibVLC. Reproduce archivos y URLs que elige el usuario. Puede invocar herramientas locales opcionales. Abrir la app y reproducir en local no requiere cuenta.
6. Envía a certificación en Partner Center y sigue el resultado allí. No afirmes compatibilidad universal de formatos, DRM ni certificación de hardware.

El paquete de vista previa (`-Preview`) sirve para validar el empaquetado. No se envía a la Store.

## Firma / Signing

Sin certificado, el ZIP y el instalador de GitHub salen sin firma Authenticode. Las sumas SHA-256 detectan cambios en los bytes; no identifican al editor.

Con un certificado de firma de código en el almacén del usuario:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Release.ps1 -OutputDirectory artifacts/releases/<versión>-signed -BuildInstaller -RequireSigning -CertificateThumbprint <huella>
```

El script firma `FluxPlayer.exe`, `FluxPlayer.dll`, los plugins propios, el instalador y, si se genera, el MSIX. Usa SHA-256 y sello de tiempo. Las claves privadas no entran en Git ni en los archivos de la release. Detalle: [CODE_SIGNING.md](CODE_SIGNING.md).

## Qué no forma parte de una publicación / Out of scope

- No instales la app en el equipo del propietario como parte de publicar, salvo que lo pida.
- No cambies ajustes de Windows, cuentas ni la biblioteca real.
- El informe de auditoría y las capturas de prueba se quedan fuera de Git.
