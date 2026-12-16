# Gemini 在本仓库的工作规则

先读并遵守 [AGENTS.md](AGENTS.md) 和 [完整开发流程](docs/DEVELOPMENT-PROCESS.md)。两线共用主检出的工具。

完成可试玩改动时，按 AGENTS.md「安装与状态」先运行 `tools/nrfw-prepare-playtest.ps1`，告知维护者已备好的线、分支、完整提交和未安装状态。只有维护者明确要求本次安装，才可执行安装。刚才准备的版本唯一时，「装上我玩玩」已足够，直接用 `tools/nrfw-install.ps1` 和 `-ExpectedCommit` 安装该版本，立即原样转发安装报告。若目标不明或检查失败，先停下说明。禁止擅自组包、强制覆盖、回滚或启动游戏。
