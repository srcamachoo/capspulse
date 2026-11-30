Set WshShell = CreateObject("WScript.Shell")
Set Fso = CreateObject("Scripting.FileSystemObject")

BaseDir = Fso.GetParentFolderName(WScript.ScriptFullName)
LocalAppData = WshShell.ExpandEnvironmentStrings("%LOCALAPPDATA%")
DotnetRoot = LocalAppData & "\Microsoft\dotnet"

If Fso.FolderExists(DotnetRoot) And WshShell.Environment("PROCESS")("DOTNET_ROOT") = "" Then
    WshShell.Environment("PROCESS")("DOTNET_ROOT") = DotnetRoot
End If

PublishExe = BaseDir & "\publish\MayusIndicador.exe"
ReleaseExe = BaseDir & "\MayusIndicador\bin\Release\net8.0-windows\MayusIndicador.exe"

If Fso.FileExists(PublishExe) Then
    WshShell.Run """" & PublishExe & """", 0, False
ElseIf Fso.FileExists(ReleaseExe) Then
    WshShell.Run """" & ReleaseExe & """", 0, False
End If
