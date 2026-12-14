Option Explicit
Dim shell, files, launcher, programFiles
Set shell = CreateObject("WScript.Shell")
Set files = CreateObject("Scripting.FileSystemObject")
programFiles = shell.ExpandEnvironmentStrings("%ProgramW6432%")
If programFiles = "%ProgramW6432%" Then programFiles = shell.ExpandEnvironmentStrings("%ProgramFiles%")
launcher = files.BuildPath(files.BuildPath(programFiles, "HDR Control"), "Toggle-HdrSdr.vbs")
If Not files.FileExists(launcher) Then
    MsgBox "Install HDR Control first.", 48, "HDR Control"
    WScript.Quit 1
End If
shell.Run Chr(34) & shell.ExpandEnvironmentStrings("%SystemRoot%\System32\wscript.exe") & Chr(34) & " //NoLogo " & Chr(34) & launcher & Chr(34) & " Watch", 0, False
