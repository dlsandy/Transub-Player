import Foundation

/// Windows-parity bootstrap / wait-for-subtitle phases shown on the video overlay.
enum SubtitleWaitPhase: Equatable {
    case idle
    case opening
    case connectingEngine
    case checkingModels
    case downloadingModel(detail: String)
    case preparingTranslate
    case startingAsr
    case generatingSource(detail: String)
    case generatingZh(detail: String)
    case waitCoverage(detail: String)
    case failed(message: String)

    var isActive: Bool {
        if case .idle = self { return false }
        return true
    }

    var title: String {
        switch self {
        case .idle:
            return ""
        case .opening:
            return "正在打开视频"
        case .connectingEngine:
            return "正在连接识别引擎"
        case .checkingModels:
            return "正在检查识别模型"
        case .downloadingModel(let detail):
            if detail.contains("翻译") || detail.contains("Gemma") || detail.contains("Murasaki")
                || detail.localizedCaseInsensitiveContains("llama") {
                return "正在下载翻译模型"
            }
            return "正在下载识别模型 whisper turbo（约 1.6 GB）"
        case .preparingTranslate:
            return "正在准备翻译模型"
        case .startingAsr:
            return "正在启动原文提取"
        case .generatingSource:
            return "正在生成原文字幕"
        case .generatingZh:
            return "正在生成译文字幕"
        case .waitCoverage:
            return "等待字幕覆盖当前位置"
        case .failed:
            return "运行库准备失败"
        }
    }

    var detail: String {
        switch self {
        case .downloadingModel(let d),
             .generatingSource(let d),
             .generatingZh(let d),
             .waitCoverage(let d):
            return d
        case .failed(let message):
            return message
        case .checkingModels:
            return "请稍候…"
        case .connectingEngine, .opening, .preparingTranslate, .startingAsr:
            return "请稍候…"
        case .idle:
            return ""
        }
    }

    var hint: String {
        switch self {
        case .generatingZh, .waitCoverage:
            return "完成后将自动播放 · 也可按空格立即开始"
        case .generatingSource:
            return "字幕会陆续跟上 · 也可按空格立即开始"
        case .downloadingModel:
            return "下载完成后将自动开始识别"
        case .failed:
            return "可重试下载，或打开设置手动安装"
        default:
            return "请稍候…"
        }
    }
}
