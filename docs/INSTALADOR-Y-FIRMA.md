# Instalador y firma digital

## Crear el instalador

```powershell
.\build.ps1 -Test -Installer
```

Genera `artifacts/Trazal-<versión>-Instalador.exe` y su huella `.sha256`. La primera vez descarga Inno Setup 6.7.3 a `build/packages`, verificando su SHA-256; no se instala en el equipo.

- La versión se cambia solo en `src/SharedAssemblyInfo.cs` (y el texto «VISTA PREVIA» de `MainWindow.xaml`).
- El script es `installer/Trazal.iss`. No cambiar `AppId`: sin él, Windows no reconoce las instalaciones anteriores.
- Si existe `authsettings.json` en la raíz, se incluye para que funcione el acceso con cuenta. Nunca poner ahí claves de servidor.

## Qué hace

- Instala para el usuario actual, sin permisos de administrador, en `%LOCALAPPDATA%\Programs\Trazal`. Requiere Windows 7 SP1 o posterior.
- Si falta .NET Framework 4.8, lo explica y ofrece abrir la página oficial de Microsoft.
- Instalar una versión nueva actualiza la anterior. Si Trazal está abierto, pide cerrarlo.
- Al desinstalar pide confirmación, recuerda usar «Descargar todas» si vas a cambiar de computadora y avisa que las obras se conservan en `%LOCALAPPDATA%\Trazal`. El desinstalador nunca borra esa carpeta.

## Advertencias de Windows

Son dos cosas distintas:

- **SmartScreen** («Windows protegió su PC») aparece con programas nuevos sin reputación. No es una detección de virus.
- **Cuarentena** ocurre cuando el antivirus considera sospechoso un archivo.

No hay forma de garantizar que ningún antivirus se queje. Lo que sí ayuda es firmar siempre con la misma identidad. Un certificado propio (autofirmado) no sirve para distribuir, y no se debe pedir a los usuarios que desactiven su antivirus.

| Opción | Costo según Microsoft | Resultado |
|---|---|---|
| Certificado OV (DigiCert, Sectigo, etc.) | 150–300 USD al año | Muestra el nombre del editor. SmartScreen puede avisar hasta ganar reputación |
| Certificado EV | Más de 400 USD al año | Igual que OV ante SmartScreen desde 2024; no compensa solo por eso |
| Azure Artifact Signing | Cerca de 10 USD al mes | No disponible para México (organizaciones: EE. UU., Canadá, UE y Reino Unido; personas: EE. UU. y Canadá) |
| Microsoft Store con paquete MSIX | Gratis | Microsoft lo firma y no hay aviso. No cubre Windows 7 y requiere preparar otro paquete |

En Windows 11, Smart App Control puede bloquear por completo un programa sin firma ni reputación.

Fuentes: [opciones de firma](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options) y [reputación de SmartScreen](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation), consultadas el 21/12/2026.

## Firmar

Con el certificado instalado o su token conectado, copia su huella y ejecuta:

```powershell
Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Format-List Subject, Thumbprint
.\build.ps1 -Test -Installer -CertificateThumbprint <huella>
```

Firma `Trazal.exe`, sus bibliotecas, el instalador y el desinstalador con SHA-256 y sello de tiempo. No guardar certificados ni contraseñas en el repositorio. Windows 7 SP1 necesita sus actualizaciones de SHA-2 para reconocer la firma.

## Si un antivirus lo pone en cuarentena

1. Comprobar que el SHA-256 del archivo coincide con el `.sha256` publicado. Si no coincide, no abrirlo.
2. Con Microsoft Defender, enviarlo como desarrollador en [Microsoft Security Intelligence](https://www.microsoft.com/wdsi/filesubmission) para que lo revisen. Requiere iniciar sesión.
3. Con otro antivirus, usar el formulario de falsos positivos de ese fabricante.
