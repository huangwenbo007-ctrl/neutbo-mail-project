package com.neutbo.neutbo_mail

import android.app.Activity
import android.app.AlertDialog
import android.content.ActivityNotFoundException
import android.content.Intent
import android.graphics.Canvas
import android.net.ConnectivityManager
import android.net.Network
import android.webkit.CookieManager
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import android.widget.Toast
import io.flutter.plugin.common.BinaryMessenger
import io.flutter.plugin.common.MethodChannel
import io.flutter.plugin.common.StandardMessageCodec
import io.flutter.plugin.platform.PlatformView
import io.flutter.plugin.platform.PlatformViewFactory
import java.io.ByteArrayInputStream
import kotlin.math.ceil

internal class FormattedMailFactory(
    private val activity: Activity,
    private val messenger: BinaryMessenger
) : PlatformViewFactory(StandardMessageCodec.INSTANCE) {
    override fun create(context: android.content.Context, viewId: Int, args: Any?): PlatformView =
        FormattedMailView(activity, MethodChannel(messenger, "com.neutbo.mail/reader/$viewId"), args as? String)
}

private class FormattedMailView(
    private val activity: Activity,
    private val channel: MethodChannel,
    document: String?
) : PlatformView {
    private val container = FrameLayout(activity)
    private var closed = false
    private var lastHeight = 0
    private val connectivity = activity.getSystemService(ConnectivityManager::class.java)
    private var reconnect: ConnectivityManager.NetworkCallback? = null
    private val web = object : WebView(activity) {
        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            val height = ceil(computeVerticalScrollRange() / resources.displayMetrics.density).toInt()
            if (height > 0 && height != lastHeight) {
                lastHeight = height
                post {
                    if (!closed && lastHeight == height) channel.invokeMethod("height", height)
                }
            }
        }
    }

    init {
        container.addView(web, FrameLayout.LayoutParams(-1, -1))
        web.settings.apply {
            javaScriptEnabled = false
            allowFileAccess = false
            allowContentAccess = false
            domStorageEnabled = false
            blockNetworkLoads = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            cacheMode = WebSettings.LOAD_NO_CACHE
            textZoom = 100
        }
        CookieManager.getInstance().setAcceptThirdPartyCookies(web, false)
        web.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val uri = request.url
                if (request.isForMainFrame && request.hasGesture() &&
                    uri.scheme == "https" && !uri.host.isNullOrBlank() && uri.userInfo == null) {
                    AlertDialog.Builder(activity)
                        .setTitle("打开邮件链接")
                        .setMessage(uri.host)
                        .setNegativeButton("取消", null)
                        .setPositiveButton("用浏览器打开") { _, _ ->
                            try {
                                activity.startActivity(Intent(Intent.ACTION_VIEW, uri).addCategory(Intent.CATEGORY_BROWSABLE))
                            } catch (_: ActivityNotFoundException) {
                                Toast.makeText(activity, "无法打开浏览器", Toast.LENGTH_SHORT).show()
                            }
                        }.show()
                }
                return true
            }

            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
                val uri = request.url
                if (uri.scheme == "data") return null
                if (!request.isForMainFrame && uri.scheme == "https" &&
                    !uri.host.isNullOrBlank() && uri.userInfo == null) return null
                return WebResourceResponse("text/plain", "UTF-8", ByteArrayInputStream(ByteArray(0)))
            }

            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                if (closed) return
                if (request.isForMainFrame) {
                    channel.invokeMethod("failed", null)
                } else if (request.url.scheme == "https") {
                    // The connection may have dropped after the document opened.
                    deferImagesIfOffline()
                }
            }

            override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
                if (!closed) channel.invokeMethod("failed", null)
                dispose()
                return true
            }
        }
        channel.setMethodCallHandler { call, result ->
            if (call.method != "load") {
                result.notImplemented()
            } else if (closed || document.isNullOrBlank() || document.length > 1500000) {
                result.error("reader", "Unable to display this message", null)
            } else {
                if (document.contains("https://", ignoreCase = true)) deferImagesIfOffline()
                web.loadDataWithBaseURL(null, document, "text/html", "UTF-8", null)
                result.success(null)
            }
        }
    }

    private fun deferImagesIfOffline() {
        val manager = connectivity ?: return
        if (reconnect != null || closed) return
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                web.post {
                    if (closed || reconnect !== this) return@post
                    stopWaitingForNetwork()
                    // WebView fetches deferred images without reloading the mail or following links.
                    web.settings.blockNetworkImage = false
                }
            }
        }
        try {
            if (manager.activeNetwork != null) return
            manager.registerDefaultNetworkCallback(callback)
        } catch (_: RuntimeException) {
            // If Android refuses a callback, leave normal WebView loading enabled.
            return
        }
        reconnect = callback
        web.settings.blockNetworkImage = true
    }

    private fun stopWaitingForNetwork() {
        val callback = reconnect ?: return
        reconnect = null
        connectivity?.unregisterNetworkCallback(callback)
    }

    override fun getView() = container

    override fun dispose() {
        if (closed) return
        closed = true
        stopWaitingForNetwork()
        channel.setMethodCallHandler(null)
        container.removeView(web)
        web.destroy()
    }
}
