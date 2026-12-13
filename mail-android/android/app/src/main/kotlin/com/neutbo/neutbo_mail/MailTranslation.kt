package com.neutbo.neutbo_mail

import com.google.android.gms.tasks.Task
import com.google.android.gms.tasks.Tasks
import com.google.mlkit.nl.languageid.LanguageIdentification
import com.google.mlkit.nl.translate.TranslateLanguage
import com.google.mlkit.nl.translate.Translation
import com.google.mlkit.nl.translate.TranslatorOptions
import io.flutter.plugin.common.MethodChannel

internal object MailTranslation {
    fun toChinese(text: String, result: MethodChannel.Result) {
        val identifier = LanguageIdentification.getClient()
        identifier.identifyLanguage(text.take(2000))
            .addOnCompleteListener { detected ->
                identifier.close()
                val language = if (detected.isSuccessful) {
                    TranslateLanguage.fromLanguageTag(detected.result)
                } else null
                when (language) {
                    null -> result.error("source_language", "无法识别正文语言，或该语言暂不支持翻译。", null)
                    TranslateLanguage.CHINESE -> result.success(null)
                    else -> translate(text, language, result)
                }
            }
    }

    private fun translate(text: String, source: String, result: MethodChannel.Result) {
        val translator = Translation.getClient(
            TranslatorOptions.Builder()
                .setSourceLanguage(source)
                .setTargetLanguage(TranslateLanguage.CHINESE)
                .build()
        )
        val output = StringBuilder(text.length)
        var task: Task<Void> = translator.downloadModelIfNeeded()
        for (part in parts(text)) {
            task = task.onSuccessTask {
                if (part.isBlank()) {
                    output.append(part)
                    Tasks.forResult<Void>(null)
                } else {
                    translator.translate(part.trim()).onSuccessTask { translated ->
                        output.append(part.takeWhile { it.isWhitespace() })
                        output.append(translated)
                        output.append(part.takeLastWhile { it.isWhitespace() })
                        Tasks.forResult<Void>(null)
                    }
                }
            }
        }
        task.addOnCompleteListener { translated ->
            translator.close()
            if (translated.isSuccessful) result.success(output.toString())
            else result.error("translation", "翻译失败。首次使用需要联网下载语言包，请稍后重试。", null)
        }
    }

    private fun parts(text: String): List<String> {
        val result = mutableListOf<String>()
        var start = 0
        while (start < text.length) {
            var end = minOf(start + 2000, text.length)
            if (end < text.length) {
                val line = text.lastIndexOf('\n', end - 1) + 1
                val space = text.lastIndexOf(' ', end - 1) + 1
                end = when {
                    line > start + 1000 -> line
                    space > start + 1000 -> space
                    text[end].isLowSurrogate() -> end - 1
                    else -> end
                }
            }
            result.add(text.substring(start, end))
            start = end
        }
        return result
    }
}
