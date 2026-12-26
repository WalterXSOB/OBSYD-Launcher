<p align="center"><img src="docs/logo.png" width="120" alt="OBSYD"></p>

# OBSYD Launcher

Launcher de Minecraft gratuito y de código abierto, con tema del End.

- Cuentas **Microsoft (premium)** y **offline**
- **Forge, NeoForge y Fabric**
- Mods, shaders y modpacks desde **Modrinth** y **CurseForge**
- **Sincronización de mods con amigos** (Radmin VPN / LAN): el launcher del anfitrión sirve la lista de mods
- Servidor dedicado integrado, copias de seguridad, perfiles con imagen, 5 temas, fondo personalizado
- Actualizaciones automáticas del launcher

> **Modo offline:** solo funciona en mundos propios y en servidores con `online-mode=false`. No evita la verificación de Mojang.

## Descargar
Ve a [Releases](../../releases/latest) y baja `OBSYD-Launcher.exe` (Windows 10/11 64 bits, no necesitas instalar .NET).

## Compilar
Requisitos: Windows, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet run
```

Para generar el exe y el `update.json`: `.\publicar.ps1`

CurseForge necesita una clave de API propia (Ajustes dentro del launcher). Se guarda solo en `%AppData%\MiLauncher\config.json`, nunca en el código.

## Comunidad y apoyo
- Discord: https://discord.gg/qN6kMZNKRA
- Donaciones: https://ko-fi.com/obsyd

## Licencia
Código bajo **GPL-3.0** (ver `LICENSE`). El nombre "OBSYD" y su logo son del autor.

OBSYD Launcher **no es un producto oficial de Minecraft** y no está afiliado a Mojang ni a Microsoft. Minecraft es marca de Mojang Studios.
