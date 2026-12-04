import DsmCore
import Foundation

/// 将 Synology Chat / Slack 风格的 `:shortcode:` 表情短码转换为标准 Unicode Emoji，
/// 并提供纯短表情判断、5 分钟消息时间分组与会话类型角标分类。
enum MobileChatEmojiShortcodes {
    private static let shortcodes: [String: String] = [
        // 笑脸与常用表情
        "grinning": "😀",
        "smiley": "😃",
        "smile": "😄",
        "grin": "😁",
        "laughing": "😆",
        "satisfied": "😆",
        "sweat_smile": "😅",
        "rofl": "🤣",
        "rolling_on_the_floor_laughing": "🤣",
        "joy": "😂",
        "face_with_tears_of_joy": "😂",
        "slightly_smiling_face": "🙂",
        "upside_down_face": "🙃",
        "wink": "😉",
        "blush": "😊",
        "innocent": "😇",
        "smiling_face_with_3_hearts": "🥰",
        "heart_eyes": "😍",
        "star_struck": "🤩",
        "kissing_heart": "😘",
        "kissing": "😗",
        "kissing_closed_eyes": "😚",
        "kissing_smiling_eyes": "😙",
        "smiling_face_with_tear": "🥲",
        "yum": "😋",
        "stuck_out_tongue": "😛",
        "stuck_out_tongue_winking_eye": "😜",
        "zany_face": "🤪",
        "stuck_out_tongue_closed_eyes": "😝",
        "money_mouth_face": "🤑",
        "hugging_face": "🤗",
        "face_with_hand_over_mouth": "🤭",
        "shushing_face": "🤫",
        "thinking": "🤔",
        "thinking_face": "🤔",
        "zipper_mouth_face": "🤐",
        "face_with_raised_eyebrow": "🤨",
        "neutral_face": "😐",
        "expressionless": "😑",
        "no_mouth": "😶",
        "smirk": "😏",
        "unamused": "😒",
        "roll_eyes": "🙄",
        "face_with_rolling_eyes": "🙄",
        "grimacing": "😬",
        "lying_face": "🤥",
        "relieved": "😌",
        "pensive": "😔",
        "sleepy": "😪",
        "drooling_face": "🤤",
        "sleeping": "😴",
        "mask": "😷",
        "face_with_thermometer": "🤒",
        "face_with_head_bandage": "🤕",
        "nauseated_face": "🤢",
        "face_vomiting": "🤮",
        "sneezing_face": "🤧",
        "hot_face": "🥵",
        "cold_face": "🥶",
        "woozy_face": "🥴",
        "dizzy_face": "😵",
        "exploding_head": "🤯",
        "cowboy_hat_face": "🤠",
        "partying_face": "🥳",
        "sunglasses": "😎",
        "nerd_face": "🤓",
        "face_with_monocle": "🧐",
        "confused": "😕",
        "worried": "😟",
        "slightly_frowning_face": "🙁",
        "frowning_face": "☹️",
        "open_mouth": "😮",
        "hushed": "😯",
        "astonished": "😲",
        "flushed": "😳",
        "pleading_face": "🥺",
        "frowning": "😦",
        "anguished": "😧",
        "fearful": "😨",
        "cold_sweat": "😰",
        "disappointed_relieved": "😥",
        "cry": "😢",
        "sob": "😭",
        "scream": "😱",
        "confounded": "😖",
        "persevere": "😣",
        "disappointed": "😞",
        "sweat": "😓",
        "weary": "😩",
        "tired_face": "😫",
        "yawning_face": "🥱",
        "triumph": "😤",
        "rage": "😡",
        "pout": "😡",
        "angry": "😠",
        "face_with_symbols_on_mouth": "🤬",
        "smiling_imp": "😈",
        "imp": "👿",
        "skull": "💀",
        "poop": "💩",
        "hankey": "💩",
        "clown_face": "🤡",
        "ghost": "👻",
        "alien": "👽",
        "robot_face": "🤖",
        "saluting_face": "🫡",
        "melting_face": "🫠",
        "see_no_evil": "🙈",
        "hear_no_evil": "🙉",
        "speak_no_evil": "🙊",
        // 手势与人物
        "wave": "👋",
        "raised_back_of_hand": "🤚",
        "hand": "✋",
        "raised_hand": "✋",
        "ok_hand": "👌",
        "v": "✌️",
        "crossed_fingers": "🤞",
        "love_you_gesture": "🤟",
        "metal": "🤘",
        "call_me_hand": "🤙",
        "point_left": "👈",
        "point_right": "👉",
        "point_up_2": "👆",
        "point_down": "👇",
        "point_up": "☝️",
        "+1": "👍",
        "thumbsup": "👍",
        "-1": "👎",
        "thumbsdown": "👎",
        "fist": "✊",
        "facepunch": "👊",
        "punch": "👊",
        "clap": "👏",
        "raised_hands": "🙌",
        "open_hands": "👐",
        "handshake": "🤝",
        "pray": "🙏",
        "muscle": "💪",
        "eyes": "👀",
        "brain": "🧠",
        "skin-tone-2": "🏻",
        "skin-tone-3": "🏼",
        "skin-tone-4": "🏽",
        "skin-tone-5": "🏾",
        "skin-tone-6": "🏿",
        // 心形与符号
        "heart": "❤️",
        "red_heart": "❤️",
        "orange_heart": "🧡",
        "yellow_heart": "💛",
        "green_heart": "💚",
        "blue_heart": "💙",
        "purple_heart": "💜",
        "black_heart": "🖤",
        "white_heart": "🤍",
        "broken_heart": "💔",
        "two_hearts": "💕",
        "sparkling_heart": "💖",
        "heartpulse": "💗",
        "cupid": "💘",
        "kiss": "💋",
        "100": "💯",
        "anger": "💢",
        "boom": "💥",
        "collision": "💥",
        "sweat_drops": "💦",
        "dash": "💨",
        "zzz": "💤",
        "speech_balloon": "💬",
        "thought_balloon": "💭",
        "fire": "🔥",
        "sparkles": "✨",
        "star": "⭐",
        "star2": "🌟",
        "zap": "⚡",
        "tada": "🎉",
        "confetti_ball": "🎊",
        "balloon": "🎈",
        "gift": "🎁",
        "trophy": "🏆",
        "crown": "👑",
        "gem": "💎",
        "rocket": "🚀",
        "white_check_mark": "✅",
        "heavy_check_mark": "✔️",
        "ballot_box_with_check": "☑️",
        "x": "❌",
        "negative_squared_cross_mark": "❎",
        "warning": "⚠️",
        "no_entry": "⛔",
        "question": "❓",
        "exclamation": "❗",
        "bulb": "💡",
        "pushpin": "📌",
        "paperclip": "📎",
        "link": "🔗",
        "lock": "🔒",
        "unlock": "🔓",
        "key": "🔑",
        "bell": "🔔",
        "loudspeaker": "📢",
        "mega": "📣",
        "memo": "📝",
        "calendar": "📅",
        "alarm_clock": "⏰",
        "hourglass": "⌛",
        // 自然、动物与日常
        "sunny": "☀️",
        "cloud": "☁️",
        "umbrella": "☔",
        "snowflake": "❄️",
        "rainbow": "🌈",
        "rose": "🌹",
        "bouquet": "💐",
        "cherry_blossom": "🌸",
        "four_leaf_clover": "🍀",
        "dog": "🐶",
        "cat": "🐱",
        "panda_face": "🐼",
        "monkey_face": "🐵",
        "pig": "🐷",
        "chicken": "🐔",
        "penguin": "🐧",
        "frog": "🐸",
        "unicorn_face": "🦄",
        "coffee": "☕",
        "tea": "🍵",
        "beer": "🍺",
        "beers": "🍻",
        "wine_glass": "🍷",
        "cake": "🍰",
        "birthday": "🎂",
        "pizza": "🍕",
        "hamburger": "🍔",
        "ramen": "🍜",
        "sushi": "🍣",
        "music": "🎵",
        "musical_note": "🎵",
        "notes": "🎶",
        "camera": "📷",
        "movie_camera": "🎥",
        "computer": "💻",
        "iphone": "📱",
        "email": "📧",
        "package": "📦",
        "airplane": "✈️",
        "car": "🚗",
        "house": "🏠",
        "moneybag": "💰",
        "ok": "🆗",
        "sos": "🆘",
        "cool": "🆒",
        "new": "🆕",
        "up": "🆙"
    ]

    /// 将文本中的已知 `:shortcode:` 替换为标准 Unicode Emoji，未收录短码与普通冒号保持原文。
    static func renderShortcodes(_ text: String) -> String {
        guard text.contains(":") else { return text }
        return text.replacing(#/:([a-zA-Z0-9_+\-]+):/#) { match -> String in
            let key = match.output.1.lowercased()
            return shortcodes[key] ?? String(match.output.0)
        }
    }

    /// 判断文本是否仅由 1~3 个纯 Emoji 组成（允许空白分隔，用于 28pt 纯表情气泡放大）。
    static func isPureShortEmoji(_ text: String) -> Bool {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, trimmed.count <= 16 else { return false }
        var emojiCount = 0
        for character in trimmed {
            if character.isWhitespace { continue }
            guard isEmojiCluster(character) else { return false }
            emojiCount += 1
            if emojiCount > 3 { return false }
        }
        return (1...3).contains(emojiCount)
    }

    private static func isEmojiCluster(_ character: Character) -> Bool {
        let scalars = character.unicodeScalars
        let hasVS16 = scalars.contains { $0.value == 0xFE0F }
        var hasVisualEmoji = false
        for scalar in scalars {
            let v = scalar.value
            let isModifierOrJoiner = v == 0xFE0F || v == 0xFE0E || v == 0x200D || v == 0x20E3
                || (0x1F3FB...0x1F3FF).contains(v)
                || (0xE0020...0xE007F).contains(v)
            if isModifierOrJoiner { continue }
            let isEmojiBlock = (0x1F300...0x1FAFF).contains(v)
                || (0x2600...0x27BF).contains(v)
                || (0x2300...0x23FF).contains(v)
                || (0x2B00...0x2BFF).contains(v)
                || (0x1F1E6...0x1F1FF).contains(v)
            if scalar.properties.isEmojiPresentation || (scalar.properties.isEmoji && (isEmojiBlock || hasVS16)) {
                hasVisualEmoji = true
            } else {
                return false
            }
        }
        return hasVisualEmoji
    }
}

/// 聊天消息 5 分钟居中时间分割线判定工具。
enum MobileChatTimestampGrouping {
    static let dividerInterval: TimeInterval = 5 * 60

    static func shouldShowDivider(at index: Int, in messages: [ChatMessage]) -> Bool {
        guard messages.indices.contains(index) else { return false }
        guard index > 0 else { return true }
        return shouldShowDivider(previous: messages[index - 1].sentAt, current: messages[index].sentAt)
    }

    static func shouldShowDivider(previous: Date?, current: Date) -> Bool {
        guard let previous else { return true }
        return current.timeIntervalSince(previous) >= dividerInterval
    }
}

/// 会话列表中的类型角标分类（私聊 / 群组 / 机器人）。
enum MobileChatConversationBadgeKind: Equatable, Sendable {
    case direct
    case group
    case bot

    var titleKey: String {
        switch self {
        case .direct: "ios.chat.kind.direct"
        case .group: "ios.chat.kind.group"
        case .bot: "ios.chat.kind.bot"
        }
    }

    static func classify(_ conversation: ChatConversation) -> Self {
        if conversation.title.localizedCaseInsensitiveContains("bot") {
            return .bot
        }
        if conversation.kind == .group,
           let count = conversation.memberCount,
           count <= 1 {
            return .bot
        }
        return conversation.kind == .direct ? .direct : .group
    }
}
