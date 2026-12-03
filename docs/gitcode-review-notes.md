# GitCode 复核说明（维护者）

公开源码树已移除成人词库明文与 LiveCam 实现；域增强改为本机 `release-only/` 密封包。

## 已对客服可陈述的事实

1. **公开 git 工作树**不再包含 `av-*.json`、完整 `ja-asr-domain-fixes.json`、`mt-trained-remaps.json`、LiveCam / Stripchat 源码。
2. 公开仓仅保留**非成人**日语 ASR 纠错：`src/TransubPlayer/Assets/ja-asr-general-fixes.json`。
3. 完整域词库以 `domain-pack.seal` 形式只存在于维护者 `release-only/`（gitignore）与**二进制安装包**，不进入 GitCode 源码树。
4. 场景关键字与成人语气 MT 提示词在 release 构建中为密封字面量，公开源码无明文 SoftKeys。

## 建议操作顺序

1. 提交并推送本清理（删除已跟踪的敏感文件 + 钩子化 + 通用 ja-asr）。
2. 在 GitCode 工单中附上本文要点，请求「违规资源未复核」复检。
3. 若对方仍扫到**历史提交**中的明文：
   - 方案 A：新建空仓，仅推送清理后的 orphan/squash 历史；
   - 方案 B：对 GitCode remote 做 `git filter-repo` 后 force-push（**仅在你明确接受改写该远端历史时**）。
4. GitHub 可保留完整历史；与 GitCode 策略可以不一致。

## 不要做的事

- 不要把 `domain-pack.seal` 或 `release-only/` 推到 GitCode。
- 不要为过审而「净化」词条译文（会伤翻译质量）；过审靠**外置**，不靠改词。
