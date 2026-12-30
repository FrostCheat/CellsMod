# CellsMod

Launcher y menú de mod para **Cell to Singularity** (Steam, Windows x64). No necesita BepInEx.

## Funciones

- Detecta el juego en ejecución y su versión.
- Comprueba la compatibilidad y las actualizaciones desde GitHub.
- Inyecta el mod con un botón.
- Menú con `F6` para añadir o fijar Darwinium y Logits, y guardar la partida.

## Requisitos

- Windows 10 u 11 de 64 bits.
- Cell to Singularity 52.46 instalado desde Steam.
- [Microsoft Visual C++ Redistributable x64](https://aka.ms/vs/17/release/vc_redist.x64.exe), en su versión más reciente.
- Conexión a internet (sin verificar la compatibilidad no se puede inyectar).

## Instalación

1. Descarga `CellsMod-Windows-x64.zip` desde [Releases](https://github.com/FrostCheat/CellsMod/releases/latest).
2. Extrae los tres archivos en una misma carpeta.
3. Abre el juego desde Steam.
4. Abre `CellsMod.exe` y pulsa **Inyectar**.
5. En el juego, pulsa `F6`.

**Haz una copia de tu partida antes de usarlo.** Los cambios se guardan en ella. Úsalo bajo tu propia responsabilidad.

## Compilar

Necesitas el SDK de .NET 8, Visual Studio 2026 con «Desarrollo para el escritorio con C++» (toolset v145) y el juego instalado. Ejecuta `Build-Clean.cmd`. El resultado queda en `dist\`.

## Problemas

Revisa `NativeBootstrap.log`, en la misma carpeta que el launcher.

Proyecto no oficial, sin relación con los desarrolladores de Cell to Singularity.