# Monitor Wizard

[English](README.md) · **Español**

Monitor Wizard cambia todos tus monitores de una computadora a otra a la vez, modificando la entrada que muestra cada uno. Se ejecuta en la PC con Windows y no necesitas instalar nada en la otra computadora.

## Funciones

- Cambia todos los monitores desde la app, el icono de la bandeja o con `Ctrl+Alt+F12`.
- **Cambio automático:** los monitores siguen a tu conmutador USB cuando un dispositivo compartido, como un micrófono, se conecta o se desconecta.
- Ajusta el brillo, el contraste, la nitidez y la entrada de cada monitor.
- Español e inglés.

## Requisitos

- Windows 10 versión 1809 o posterior, de 64 bits (x64).
- Monitores conectados a ambas computadoras, con DDC/CI activado en su menú.
- Un conmutador USB, solo para el cambio automático.

## Instalación

Descarga una de estas opciones desde [Releases](https://github.com/JaMinsane/monitor-wizard/releases):

- `MonitorWizard-x.y.z-setup.exe`: instalador. No necesita permisos de administrador.
- `MonitorWizard-x.y.z-portable.zip`: descomprime la carpeta y abre `MonitorWizard.exe`.

La app todavía no está firmada, así que Windows puede mostrar una advertencia. Si confías en la descarga, elige **Más información > Ejecutar de todas formas**. Los equipos con Smart App Control activado pueden bloquearla.

Al cerrar la ventana, la app sigue en la bandeja. Para salir, haz clic derecho en su icono y elige **Salir**.

La configuración y los registros se guardan en `%LOCALAPPDATA%\MonitorWizard`. Al desinstalar se conservan; borra esa carpeta para eliminarlos.

## Primeros pasos

1. En **Configuración**, pon nombre a ambas computadoras y comprueba qué entrada usa cada una en cada monitor.
2. Para el cambio automático, elige un dispositivo conectado a tu conmutador USB.

## Compilar

Necesitas Windows y el [SDK de .NET 10](https://dotnet.microsoft.com/download).

```powershell
dotnet build MonitorWizard.csproj -p:Platform=x64 -p:WindowsPackageType=None
```

En VS Code, pulsa `F5`.

Para crear el instalador y el ZIP en `artifacts\release`:

```powershell
winget install JRSoftware.InnoSetup
```

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

## Contribuir

La compatibilidad con DDC/CI varía entre monitores. Si alguno de los tuyos no funciona bien, [abre un issue](https://github.com/JaMinsane/monitor-wizard/issues/new) con:

- El modelo del monitor y cómo está conectado a cada computadora.
- Qué esperabas y qué ocurrió.
- El registro de depuración, si puedes: **Configuración > Diagnóstico > Abrir carpeta**.

Todo pull request es bienvenido. Para cambios grandes, abre primero un issue y comentamos la idea.

## Licencia

[MIT](LICENSE) © 2026 James Jaramillo
