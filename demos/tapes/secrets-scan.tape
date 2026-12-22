# The SonarQube CLI catching a hardcoded GitHub token, rendered the same way every time.
# Needs SONARQUBE_CLI_TOKEN + SONARQUBE_CLI_ORG set in your shell; demos/Render-Tapes.ps1 passes them through.
Output demos/out/secrets-scan.gif
Output demos/out/secrets-scan.mp4

Set Shell "bash"
Set FontSize 22
Set Width 1280
Set Height 720
Set Padding 30
Set Theme "Catppuccin Mocha"
Set TypingSpeed 45ms

Hide
Type "cd $(mktemp -d) && export PS1='$ ' && clear" Enter
# The sample token (from the CLI's own docs) is assembled at render time, so this file never holds a
# full secret; otherwise the repo's pre-commit secrets hook would refuse to commit it.
Type `printf 'github_token = "%s%s"\n' ghp_CID7e8gGxQcM IJeFmEfRsV3zkXPUC42CjFbm > config.ini && clear` Enter
Sleep 500ms
Show

Type "cat config.ini"
Sleep 400ms
Enter
Sleep 1.5s

Type "sonar analyze secrets config.ini"
Sleep 400ms
Enter
Sleep 6s

Type "echo $?   # 51 = secret found, so a hook or CI step fails"
Sleep 400ms
Enter
Sleep 3s
