# 贡献指南

感谢关注并参与贡献！

## 贡献流程

1. 建议先通过 Issue 说明要修复的问题或新增的功能，避免重复劳动。
2. 从 `main` 分支拉出新分支进行修改（如 `feat/xxx`、`fix/xxx`）。
3. 保持改动聚焦，提交前在本地完成相应的构建或检查。
4. 发起 Pull Request，说明改动内容与验证方式；CI 通过后再合并。

## 提交信息约定（Conventional Commits）

提交信息采用轻量 [Conventional Commits](https://www.conventionalcommits.org/zh-hans/) 约定，格式为：

```text
<type>: <简短描述>
```

常用前缀：

- `feat`：新增功能
- `fix`：修复缺陷
- `ci`：CI / 工作流配置调整
- `docs`：文档改动
- `chore`：杂务、依赖或构建辅助改动
- `test`：测试相关改动

这是轻量约定，用于保持提交历史清晰可读，不设 CI 强制拦截。
