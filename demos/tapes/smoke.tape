# Pipeline check that needs no SonarQube login: proves the image, fonts and output paths work.
Output demos/out/smoke.gif

Set Shell "bash"
Set FontSize 22
Set Width 1100
Set Height 500
Set Padding 30
Set Theme "Catppuccin Mocha"

Hide
Type "export PS1='$ ' && clear" Enter
Show

Type "sonar --version"
Sleep 300ms
Enter
Sleep 2s
Type "sonar analyze secrets --help | head -8"
Sleep 300ms
Enter
Sleep 3s
