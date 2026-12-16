Option Explicit
Dim shell, files, launcher, folder
Set shell = CreateObject("WScript.Shell")
Set files = CreateObject("Scripting.FileSystemObject")
On Error Resume Next
folder = shell.RegRead("HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\HdrContextMenu.Bootstrap\InstallLocation")
On Error GoTo 0
launcher = files.BuildPath(folder, "Toggle-HdrSdr.vbs")
If Len(folder) = 0 Or Not files.FileExists(launcher) Then
    MsgBox "Install HDR Control first.", 48, "HDR Control"
    WScript.Quit 1
End If
shell.Run Chr(34) & shell.ExpandEnvironmentStrings("%SystemRoot%\System32\wscript.exe") & Chr(34) & " //NoLogo " & Chr(34) & launcher & Chr(34) & " Watch", 0, False
