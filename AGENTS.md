# FluxPlayer

Reproductor de música y video para Windows. Código abierto, GPL v3: https://github.com/cbatista96/FluxPlayer

Las instrucciones de este archivo mandan sobre las de la carpeta padre. Este no es un sitio web: no copies ni apliques la guía SEO.

Trabaja solo en `main`, en `G:\Proyectos\Trabajo\FluxPlayer`. No dejes ramas ni worktrees aparte.

## Idioma

- Habla con el propietario en español.
- Comentarios de código, documentación técnica, commits y pull requests: inglés.
- Textos visibles, changelog y notas de versión: inglés y español. En GitHub, inglés primero.

## Publicar

Todas las guías están en el proyecto:

- [docs/GITHUB-RELEASE.md](docs/GITHUB-RELEASE.md) — proceso completo de GitHub y Microsoft Store
- [docs/BUILDING.md](docs/BUILDING.md) — compilar y empaquetar
- [docs/MICROSOFT_STORE.md](docs/MICROSOFT_STORE.md) — ficha y envío a la Store
- [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md) — firma
- [docs/RELEASE_NOTES.md](docs/RELEASE_NOTES.md) — notas de cada versión
- [docs/TESTING.md](docs/TESTING.md) — pruebas

No crees commits, etiquetas, releases, firmas ni envíos a la Store salvo que el propietario lo pida. El flujo `.github/workflows/release.yml` es manual.

La versión está en `FluxPlayer/FluxPlayer.csproj`. Cada cambio visible se anota en `[Sin publicar]` de `CHANGELOG.md` y en `[Unreleased]` de `CHANGELOG.en.md`.

## Compilar y probar

```powershell
dotnet restore FluxPlayer.sln -p:Platform=x64
dotnet build FluxPlayer.sln -c Release -p:Platform=x64 -warnaserror
dotnet run --project FluxPlayer.Tests/FluxPlayer.Tests.csproj -c Release -- --managed-only
dotnet run --project FluxPlayer.Tests/FluxPlayer.Tests.csproj -c Release
```

Usa la configuración x64. No publiques binarios, registros, ajustes locales ni informes de auditoría en Git.
