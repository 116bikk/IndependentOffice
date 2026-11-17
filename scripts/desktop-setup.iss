; Inno Setup source for an optional, unsigned per-user preview installer.
; scripts/pack-desktop.ps1 compiles this only when ISCC.exe is already installed.
; The zip package is the required deliverable and does not depend on this file.
; Do not commit the generated setup EXE, a signing certificate, or ISCC.exe.

#ifndef PublishDir
  #error Compile with /DPublishDir=path-to-self-contained-publish
#endif
#ifndef OutputDir
  #error Compile with /DOutputDir=path-under-artifacts
#endif

[Setup]
AppId={{8C4E2A71-6B19-4F0D-9E33-5A7C1D84B2F6}}
AppName=独立文字
AppVersion=2026.11-preview
AppVerName=独立文字 2026.11 预览
AppPublisher=IndependentOffice
VersionInfoDescription=独立文字开发预览（未签名）
DefaultDirName={localappdata}\独立文字
DefaultGroupName=独立文字
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=IndependentOffice-Writer-win-x64-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
MinVersion=10.0
UninstallDisplayIcon={app}\IndependentOffice.Writer.exe
CloseApplications=no
RestartApplications=no
WizardStyle=modern

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pfx,*.p12,*.pem,*.key,*.session,*.chat,*.lock,*.tmp,*.user,*.suo,*.docx,*.doc,*.pdf,*.xlsx,*.xls,*.pptx,*.ppt,*.png,*.jpg,*.jpeg,*.gif,*.webp,*.bmp,*.ico,*.zip,ai-settings.json,.env,.env.*,machine-inventory.json,machines.json,wps-registry.json,wps-executable.json,commands.json,dotnet-info.txt,mcp-config-sections.json,evidence\*,chat-history\*,recovery\*"

[Icons]
Name: "{group}\独立文字"; Filename: "{app}\IndependentOffice.Writer.exe"
