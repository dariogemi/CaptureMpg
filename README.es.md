<div align="center">

🇺🇸 [English](README.md) | 🇪🇸 **Español**

# 📸 CaptureMpg

**Capturador de pantalla local con anotaciones, difuminado real y grabador `.mpg` multimonitor para Windows 10/11 (inspirado en CleanShot).**

*Selecciona un área de la pantalla, señala detalles con flechas, difumina datos privados directamente en el PNG exportado, copia o guarda en local y graba pantalla completa en `.mpg` con audio del sistema (WASAPI) + micrófonos — 100 % local, sin nube ni dependencias NuGet externas.*

[![Build Status](https://github.com/dariogemi/CaptureMpg/actions/workflows/ci.yml/badge.svg)](https://github.com/dariogemi/CaptureMpg/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows&logoColor=white)](#instalación)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981.svg)](LICENSE)
[![100% Local](https://img.shields.io/badge/Privacidad-100%25%20Local-0EA5E9)](#-características-principales)
[![Zero NuGet](https://img.shields.io/badge/Dependencias-Cero%20NuGet-F59E0B)](#-arquitectura-y-verificación)

</div>

---

## ✨ Difuminado real y flechas horneadas en el PNG

Tanto la vista previa del editor como la exportación/copiado en PNG pasan exactamente por el mismo motor `ImageRenderer`, garantizando que los datos privados queden realmente difuminados dentro de los píxeles del PNG final.

| Antes (Captura original) | Después (PNG exportado con difuminado y flecha en `CaptureMpg`) |
| :---: | :---: |
| ![Captura original](docs/assets/before-capture.png) | ![PNG exportado con difuminado y flecha](docs/assets/after-blur-arrow.png) |

---

## 🚀 Características principales

- **Barra flotante sencilla y arrastrable**: siempre visible encima de tus ventanas con acceso rápido a captura de área, pantalla completa, grabación `.mpg`, carpeta de salida e icono en bandeja del sistema.
- **Selector de área multimonitor**: congela todo el escritorio virtual al instante (incluso con monitores de distinta resolución) para capturar menús o tooltips sin que desaparezcan.
- **Editor de anotaciones**:
  - **Flechas** vectoriales suavizadas con sombra sutil.
  - **Difuminado gaussiano real de 3 pasadas** (`LockBits` en memoria) y **Pixelado** para ocultar contraseñas, correos, tokens y datos privados.
  - **Marco, Resaltador, Lápiz, Texto**, Mover/Borrar (`Supr`), Deshacer (`Ctrl+Z`), Rehacer (`Ctrl+Y`) y Limpiar.
  - **Copiar PNG (`Ctrl+C`)** al portapapeles (incluye formato `Bitmap` y stream `PNG` para pegar sin pérdida en Discord, Slack, Chrome, Word, etc.) y **Guardar PNG (`Ctrl+S`)**.
- **Grabación de pantalla completa en `.mpg`**:
  - **Selección individual o múltiple de monitores** conectados.
  - **Audio del sistema (WASAPI Loopback)** mediante COM nativo de Windows Core Audio — **sin necesidad de activar "Mezcla Estéreo" ni cables virtuales**, con relleno de silencio sincronizado por reloj.
  - **Múltiples dispositivos de entrada**: selecciona uno o varios micrófonos / líneas activas y mézclalos en MPEG-2 + MP2 (`.mpg`).
- **100 % local**: sin cuentas, sin subidas a la nube ni paquetes NuGet de terceros.

---

## 📊 Comparativa

| Característica | **CaptureMpg** | CleanShot X | Recortes de Windows | ShareX |
| :--- | :---: | :---: | :---: | :---: |
| **Plataforma** | Windows 10/11 | Solo macOS | Windows 10/11 | Windows |
| **Barra flotante estilo CleanShot** | ✅ | ✅ | ❌ | ❌ |
| **Difuminado gaussiano real en PNG** | ✅ | ✅ | ❌ | ✅ |
| **Audio del sistema WASAPI nativo** | ✅ | ✅ | Parcial | Requiere plugin |
| **Grabación `.mpg` multimonitor + múltiples mics** | ✅ | ❌ (`.mp4`/`.mov`) | ❌ (`.mp4`) | Configuración compleja |
| **100 % local y sin NuGet externos** | ✅ | De pago / Nube opc. | Integrado | Plugins pesados |
| **Código abierto (MIT)** | ✅ | ❌ | ❌ | ✅ |

---

## 📦 Instalación

### Requisitos previos
1. **Windows 10 o Windows 11** (64 bits)
2. **[.NET 10 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)**:
   ```powershell
   winget install Microsoft.DotNet.SDK.10
   ```
3. **FFmpeg** *(necesario solo para grabar video `.mpg`; las capturas y edición PNG funcionan sin FFmpeg)*:
   ```powershell
   winget install Gyan.FFmpeg
   # o con Scoop:
   scoop install ffmpeg
   ```

### Opción 1: Instalador automático en PowerShell (Recomendado)

Clona el repositorio y ejecuta el script de instalación para compilar en Release y crear accesos directos en el **Escritorio** y **Menú Inicio**:

```powershell
git clone https://github.com/dariogemi/CaptureMpg.git
cd CaptureMpg
powershell -ExecutionPolicy Bypass -File .\scripts\install.ps1
```

*(Usa `-CreateShortcut:$false` si solo quieres compilar en `.\publish\` sin crear accesos directos.)*

### Opción 2: Ejecutar desde código fuente

```powershell
git clone https://github.com/dariogemi/CaptureMpg.git
cd CaptureMpg
dotnet run --project CaptureMpg\CaptureMpg.csproj -c Release
```

### Opción 3: Descarga portable (GitHub Releases)

Descarga `CaptureMpg-win-x64.zip` desde la sección [Releases](https://github.com/dariogemi/CaptureMpg/releases), descomprímelo y ejecuta `CaptureMpg.exe`.

---

## ⌨️ Atajos de teclado y carpetas de salida

| Atajo | Contexto | Acción |
| :--- | :--- | :--- |
| `Ctrl + Shift + A` | Global | Capturar área de pantalla |
| `Ctrl + Shift + R` | Global | Iniciar / Detener grabación `.mpg` |
| `Esc` / Clic derecho | Selector de área | Cancelar captura |
| `Ctrl + C` | Editor | Copiar PNG al portapapeles |
| `Ctrl + S` | Editor | Guardar PNG rápido |
| `Ctrl + Z` / `Ctrl + Y` | Editor | Deshacer / Rehacer |
| `Supr` | Editor | Eliminar anotación seleccionada |

- **Capturas PNG**: `%USERPROFILE%\Pictures\CaptureMpg\CaptureMpg_yyyyMMdd_HHmmss.png`
- **Grabaciones MPG**: `%USERPROFILE%\Videos\CaptureMpg\CaptureMpg_yyyyMMdd_HHmmss.mpg`

---

## 🏗️ Arquitectura y verificación automática

```text
CaptureMpg/
├── CaptureMpg.sln
├── CaptureMpg/
│   ├── Models/AnnotationModels.cs       # Modelos de flecha, difuminado, pixelado, marco, texto
│   ├── Services/ImageRenderer.cs        # Desenfoque gaussiano 3 pasadas, PNG y portapapeles
│   ├── Services/ScreenCaptureService.cs # Enumeración de monitores, captura y recorte
│   ├── Services/WasapiAudioService.cs   # Interop COM Core Audio (loopback + micrófonos)
│   ├── Services/ScreenRecorderService.cs# Grabación multimonitor gdigrab + muxing MPEG-2/MP2
│   ├── Services/SelfTestRunner.cs       # Suite --verify para PNG, difuminado y MPG
│   └── Views/                           # Barra flotante, selector de área y editor
├── scripts/install.ps1                  # Instalador Windows con accesos directos
└── docs/assets/                         # Imágenes Antes/Después del difuminado
```

Ejecuta la autoverificación en cualquier momento:

```powershell
.\CaptureMpg\bin\Release\net10.0-windows\CaptureMpg.exe --verify .\verify_output
```

---

## 🤝 Contribuciones y Licencia

Las contribuciones, reportes de errores y sugerencias son bienvenidos. Consulta [CONTRIBUTING.md](CONTRIBUTING.md).
Publicado bajo licencia [MIT](LICENSE).

<div align="center">

**Si CaptureMpg te resulta útil en tu día a día en Windows, ¡regálanos una ⭐ en GitHub!**

</div>
