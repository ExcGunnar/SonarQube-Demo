# VHS (terminal recorder by Charm) + the SonarQube CLI, so terminal demos render identically every time.
# Build:  docker build -t sonar-vhs demos/vhs
# Render: see demos/Render-Tapes.ps1
FROM ghcr.io/charmbracelet/vhs:latest

RUN apt-get update \
 && apt-get install -y --no-install-recommends curl ca-certificates git \
 && rm -rf /var/lib/apt/lists/*

# Official install script from the sonarqube-cli README (Linux x86-64 / ARM64).
RUN curl -fsSL https://raw.githubusercontent.com/SonarSource/sonarqube-cli/refs/heads/master/user-scripts/install.sh | bash
ENV PATH="/root/.local/share/sonarqube-cli/bin:${PATH}"
