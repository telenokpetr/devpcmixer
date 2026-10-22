' Запускает Фродо (Ирину) без окна консоли. Журнал: frodo.log рядом. Состояние и разговор видны в DeckPanel: Настройки -> Голосовой помощник.
Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
folder = fso.GetParentFolderName(WScript.ScriptFullName)
shell.CurrentDirectory = folder
shell.Run "cmd /c """"" & folder & "\start-frodo.bat"" > """ & folder & "\frodo.log"" 2>&1""", 0, False
