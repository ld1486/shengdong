package cn.shengdong.app;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.speech.RecognitionListener;
import android.speech.RecognizerIntent;
import android.speech.SpeechRecognizer;
import android.speech.tts.TextToSpeech;
import android.util.Log;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.ConsoleMessage;
import android.webkit.JsResult;
import android.webkit.JavascriptInterface;
import android.webkit.PermissionRequest;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;

import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/** 声动手机端：原生外壳 + 服务端下发的网页，语音识别与朗读走系统能力。 */
public class MainActivity extends Activity {

    private static final String TAG = "Shengdong";
    private static final int REQ_SETUP = 1001;
    private static final int REQ_MIC = 1002;

    private WebView webView;
    private ProgressBar progress;
    private LinearLayout errorView;
    private TextView errorDetail;
    private TextToSpeech tts;
    private boolean ttsReady;
    private String pendingSpeech;
    private float pendingRate = 1f;
    private SpeechRecognizer recognizer;
    private boolean recognizing;
    private boolean waitingMic;
    /** 内置离线识别；优先于系统识别（系统识别在国内基本都是云端，会报需要网络）。 */
    private VoskSpeech offlineSpeech;
    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private String serverUrl = "";

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        applyPresetServer(getIntent());
        buildUi();
        initTts();
        initOfflineSpeech();
        initRecognizer();

        serverUrl = AppConfig.serverUrl(this);
        if (serverUrl.isEmpty()) {
            startActivityForResult(new Intent(this, SetupActivity.class), REQ_SETUP);
        } else {
            loadServer(serverUrl);
        }
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        if (applyPresetServer(intent)) {
            loadServer(AppConfig.serverUrl(this));
        }
    }

    /**
     * 支持批量部署时预置服务器地址：
     * adb shell am start -n cn.shengdong.app/.MainActivity -e server http://192.168.1.10:5180
     */
    private boolean applyPresetServer(Intent intent) {
        if (intent == null) {
            return false;
        }
        String preset = intent.getStringExtra("server");
        if (preset == null || preset.trim().isEmpty()) {
            return false;
        }
        String normalized = AppConfig.normalize(preset);
        if (normalized.isEmpty()) {
            return false;
        }
        AppConfig.saveServerUrl(this, normalized);
        return true;
    }

    // ---------------------------------------------------------------- 界面

    private void buildUi() {
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(Ui.bg(this));

        webView = new WebView(this);
        configureWebView();
        root.addView(webView, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        progress = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progress.setMax(100);
        progress.setProgressTintList(ColorStateList.valueOf(Ui.BRAND));
        progress.setProgressBackgroundTintList(ColorStateList.valueOf(0x00000000));
        FrameLayout.LayoutParams progressParams = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 3));
        progressParams.gravity = Gravity.TOP;
        root.addView(progress, progressParams);

        errorView = buildErrorView();
        errorView.setVisibility(View.GONE);
        root.addView(errorView, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        setContentView(root);
    }

    private LinearLayout buildErrorView() {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setGravity(Gravity.CENTER);
        box.setBackgroundColor(Ui.bg(this));
        box.setPadding(Ui.dp(this, 30), Ui.dp(this, 30), Ui.dp(this, 30), Ui.dp(this, 30));

        TextView title = new TextView(this);
        title.setText("连不上服务器");
        title.setTextColor(Ui.ink(this));
        title.setTextSize(20);
        title.setTypeface(title.getTypeface(), android.graphics.Typeface.BOLD);
        box.addView(title);

        errorDetail = new TextView(this);
        errorDetail.setTextColor(Ui.muted(this));
        errorDetail.setTextSize(14);
        errorDetail.setLineSpacing(Ui.dp(this, 4), 1f);
        errorDetail.setGravity(Gravity.CENTER);
        LinearLayout.LayoutParams detailParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        detailParams.topMargin = Ui.dp(this, 12);
        box.addView(errorDetail, detailParams);

        Button retry = Ui.primaryButton(this, "重新连接");
        retry.setOnClickListener(v -> loadServer(serverUrl));
        LinearLayout.LayoutParams retryParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 50));
        retryParams.topMargin = Ui.dp(this, 22);
        box.addView(retry, retryParams);

        Button change = Ui.secondaryButton(this, "修改服务器地址");
        change.setOnClickListener(v -> openSetup());
        LinearLayout.LayoutParams changeParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 50));
        changeParams.topMargin = Ui.dp(this, 10);
        box.addView(change, changeParams);
        return box;
    }

    private void configureWebView() {
        WebSettings settings = webView.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        settings.setDatabaseEnabled(true);
        settings.setLoadWithOverviewMode(true);
        settings.setUseWideViewPort(true);
        settings.setSupportZoom(false);
        settings.setBuiltInZoomControls(false);
        settings.setDisplayZoomControls(false);
        settings.setMediaPlaybackRequiresUserGesture(false);
        settings.setTextZoom(100);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_ALWAYS_ALLOW);
        settings.setCacheMode(WebSettings.LOAD_DEFAULT);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            settings.setSafeBrowsingEnabled(false);
        }

        webView.setBackgroundColor(Ui.bg(this));
        webView.setOverScrollMode(View.OVER_SCROLL_NEVER);
        webView.addJavascriptInterface(new Bridge(), "ShengdongNative");
        webView.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                return handleUrl(request.getUrl());
            }

            @Override
            public void onPageFinished(WebView view, String url) {
                progress.setVisibility(View.GONE);
            }

            @Override
            public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                if (request.isForMainFrame()) {
                    showError("请确认服务端已启动，手机与电脑在同一个 Wi-Fi，地址填写正确。"
                            + "\n\n当前地址：" + serverUrl
                            + "\n错误信息：" + error.getDescription());
                }
            }
        });

        webView.setWebChromeClient(new WebChromeClient() {
            @Override
            public void onProgressChanged(WebView view, int newProgress) {
                progress.setProgress(newProgress);
                progress.setVisibility(newProgress >= 100 ? View.GONE : View.VISIBLE);
                if (newProgress > 15 && errorView.getVisibility() == View.VISIBLE) {
                    errorView.setVisibility(View.GONE);
                }
            }

            @Override
            public void onPermissionRequest(final PermissionRequest request) {
                runOnUiThread(() -> {
                    boolean wantsAudio = false;
                    for (String resource : request.getResources()) {
                        if (PermissionRequest.RESOURCE_AUDIO_CAPTURE.equals(resource)) {
                            wantsAudio = true;
                        }
                    }
                    if (wantsAudio && checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                            == PackageManager.PERMISSION_GRANTED) {
                        request.grant(new String[]{PermissionRequest.RESOURCE_AUDIO_CAPTURE});
                    } else {
                        request.deny();
                    }
                });
            }

            @Override
            public boolean onConsoleMessage(ConsoleMessage consoleMessage) {
                Log.d(TAG, "console: " + consoleMessage.message());
                return true;
            }

            @Override
            public boolean onJsAlert(WebView view, String url, String message, JsResult result) {
                showJsDialog(null, message, "知道了", null, result);
                return true;
            }

            @Override
            public boolean onJsConfirm(WebView view, String url, String message, JsResult result) {
                showJsDialog("声动", message, "确定", "取消", result);
                return true;
            }
        });
    }

    /** 用应用内对话框替换 WebView 默认的 “The page at ... says” 提示。 */
    private void showJsDialog(String title, String message, String positive,
                              String negative, final JsResult result) {
        AlertDialog.Builder builder = new AlertDialog.Builder(this)
                .setMessage(message)
                .setCancelable(false)
                .setPositiveButton(positive, (dialog, which) -> result.confirm());
        if (title != null) {
            builder.setTitle(title);
        }
        if (negative != null) {
            builder.setNegativeButton(negative, (dialog, which) -> result.cancel());
        } else {
            builder.setOnCancelListener(dialog -> result.cancel());
        }
        builder.show();
    }

    private boolean handleUrl(Uri uri) {
        if (uri == null) {
            return false;
        }
        String scheme = uri.getScheme() == null ? "" : uri.getScheme();
        if (scheme.startsWith("http")) {
            String host = uri.getHost();
            String serverHost = Uri.parse(serverUrl).getHost();
            if (host != null && host.equals(serverHost)) {
                return false;
            }
        }
        try {
            startActivity(new Intent(Intent.ACTION_VIEW, uri));
        } catch (Exception ignored) {
            // 没有可处理该链接的应用时忽略。
        }
        return true;
    }

    private void loadServer(String base) {
        if (base == null || base.isEmpty()) {
            return;
        }
        serverUrl = base;
        errorView.setVisibility(View.GONE);
        progress.setProgress(0);
        progress.setVisibility(View.VISIBLE);
        // WebView 的 prefers-color-scheme 不一定跟随系统，这里把当前明暗直接带进 URL。
        String night = (Flavor.WEB_PATH.contains("?") ? "&" : "?") + "night=" + (Ui.isNight(this) ? "1" : "0");
        webView.loadUrl(base + Flavor.WEB_PATH + night);
    }

    private void showError(String message) {
        progress.setVisibility(View.GONE);
        errorDetail.setText(message);
        errorView.setVisibility(View.VISIBLE);
    }

    private void openSetup() {
        startActivityForResult(new Intent(this, SetupActivity.class), REQ_SETUP);
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQ_SETUP) {
            return;
        }
        if (resultCode == RESULT_OK) {
            loadServer(AppConfig.serverUrl(this));
        } else if (webView.getUrl() == null) {
            finish();
        }
    }

    @Override
    public void onBackPressed() {
        if (errorView.getVisibility() == View.VISIBLE) {
            finish();
            return;
        }
        if (webView.canGoBack()) {
            webView.goBack();
            return;
        }
        new AlertDialog.Builder(this)
                .setTitle("声动")
                .setItems(new String[]{"修改服务器地址", "退出应用"}, (dialog, which) -> {
                    if (which == 0) {
                        openSetup();
                    } else {
                        finish();
                    }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    // ---------------------------------------------------------------- 语音

    private void initTts() {
        tts = new TextToSpeech(getApplicationContext(), status -> {
            if (status != TextToSpeech.SUCCESS) {
                ttsReady = false;
                return;
            }
            int result = tts.setLanguage(Locale.US);
            ttsReady = result != TextToSpeech.LANG_MISSING_DATA
                    && result != TextToSpeech.LANG_NOT_SUPPORTED;
            if (ttsReady && pendingSpeech != null) {
                speakInternal(pendingSpeech, pendingRate);
                pendingSpeech = null;
            }
        });
    }

    private void speakInternal(String text, float rate) {
        if (text == null || text.trim().isEmpty()) {
            return;
        }
        if (!ttsReady) {
            pendingSpeech = text;
            pendingRate = rate <= 0 ? 1f : rate;
            return;
        }
        tts.setSpeechRate(rate <= 0 ? 1f : rate);
        tts.speak(text, TextToSpeech.QUEUE_FLUSH, null, "sd-" + System.currentTimeMillis());
    }

    private void initRecognizer() {
        if (!SpeechRecognizer.isRecognitionAvailable(this)) {
            return;
        }
        recognizer = SpeechRecognizer.createSpeechRecognizer(this);
        recognizer.setRecognitionListener(new RecognitionListener() {
            @Override
            public void onReadyForSpeech(Bundle params) {
            }

            @Override
            public void onBeginningOfSpeech() {
            }

            @Override
            public void onRmsChanged(float rmsdB) {
            }

            @Override
            public void onBufferReceived(byte[] buffer) {
            }

            @Override
            public void onEndOfSpeech() {
            }

            @Override
            public void onError(int error) {
                recognizing = false;
                clearRecognizerReset();
                emitSpeechError(speechErrorText(error));
            }

            @Override
            public void onResults(Bundle results) {
                recognizing = false;
                clearRecognizerReset();
                ArrayList<String> texts = results.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION);
                if (texts == null || texts.isEmpty()) {
                    emitSpeechError("没有听清，请再说一次。");
                    return;
                }
                emitSpeechResult(texts.get(0));
            }

            @Override
            public void onPartialResults(Bundle partialResults) {
            }

            @Override
            public void onEvent(int eventType, Bundle params) {
            }
        });
    }

    private void initOfflineSpeech() {
        offlineSpeech = new VoskSpeech(this, new VoskSpeech.Callback() {
            @Override
            public void onReady() {
                // 模型就绪，无需打扰用户。
            }

            @Override
            public void onResult(String text) {
                emitSpeechResult(text);
            }

            @Override
            public void onError(String message) {
                emitSpeechError(message);
            }

            @Override
            public void onState(String message) {
                emitSpeechState(message);
            }
        });
    }

    private void startSpeechInternal() {
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            waitingMic = true;
            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, REQ_MIC);
            return;
        }
        // 优先本机离线识别：系统识别在国内机型上多为云端，没有 Google 服务就报“需要网络”。
        if (offlineSpeech != null && offlineSpeech.loadFailure() == null) {
            offlineSpeech.start();
            return;
        }
        startSystemSpeech();
    }

    private void startSystemSpeech() {
        if (recognizer == null) {
            emitSpeechError("这台手机没有离线识别模型，也没有可用的语音识别服务，请改用键盘输入英文。");
            return;
        }
        if (recognizing) {
            return;
        }
        Intent intent = new Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH);
        intent.putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM);
        intent.putExtra(RecognizerIntent.EXTRA_LANGUAGE, "en-US");
        intent.putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 3);
        // 先请求离线识别，能省一次云端往返；设备没有离线包时系统会自己忽略。
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) {
            intent.putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true);
        }
        try {
            recognizer.startListening(intent);
            recognizing = true;
            scheduleRecognizerReset();
        } catch (Exception ex) {
            emitSpeechError("语音识别启动失败，请直接输入英文。");
        }
    }

    /**
     * 系统识别器回调缺失时的兜底。
     * 之前 recognizing 只在 onError/onResults 里复位，回调一旦不来就永远是 true，
     * 后面每一题都会被 startSystemSpeech 的守卫静默吃掉，表现为“第一题之后彻底没反应”。
     */
    private final Runnable recognizerReset = new Runnable() {
        @Override
        public void run() {
            if (!recognizing) {
                return;
            }
            recognizing = false;
            try {
                if (recognizer != null) {
                    recognizer.cancel();
                }
            } catch (Exception ignored) {
            }
            emitSpeechError("识别超时，请重试。");
        }
    };

    private void scheduleRecognizerReset() {
        mainHandler.removeCallbacks(recognizerReset);
        mainHandler.postDelayed(recognizerReset, 25000);
    }

    private void clearRecognizerReset() {
        mainHandler.removeCallbacks(recognizerReset);
        try {
            if (recognizer != null) {
                recognizer.cancel();
            }
        } catch (Exception ignored) {
        }
    }
    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != REQ_MIC) {
            return;
        }
        waitingMic = false;
        if (grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED) {
            startSpeechInternal();
        } else {
            emitSpeechError("没有麦克风权限，语音输入不可用，请直接输入英文。");
        }
    }

    private String speechErrorText(int error) {
        switch (error) {
            case SpeechRecognizer.ERROR_AUDIO:
                return "麦克风没有采集到声音，请检查后重试。";
            case SpeechRecognizer.ERROR_CLIENT:
                return "语音识别已取消。";
            case SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS:
                return "请允许麦克风权限后再试。";
            case SpeechRecognizer.ERROR_NETWORK:
            case SpeechRecognizer.ERROR_NETWORK_TIMEOUT:
                return "语音识别需要网络，请检查网络后重试。";
            case SpeechRecognizer.ERROR_NO_MATCH:
            case SpeechRecognizer.ERROR_SPEECH_TIMEOUT:
                return "没有听清，请再说一次。";
            case SpeechRecognizer.ERROR_RECOGNIZER_BUSY:
                return "识别服务正忙，请稍后再试。";
            case SpeechRecognizer.ERROR_SERVER:
                return "识别服务暂时不可用，请直接输入英文。";
            case 12: // ERROR_LANGUAGE_NOT_SUPPORTED
            case 13: // ERROR_LANGUAGE_UNAVAILABLE
                return "手机没有安装英文识别包，请改用键盘输入英文。";
            default:
                return "语音识别没有成功，请直接输入。";
        }
    }

    private void emitSpeechResult(String text) {
        evalJs("window.__sdSpeechResult&&window.__sdSpeechResult(" + JSONObject.quote(text) + ")");
    }

    private void emitSpeechState(String message) {
        evalJs("window.__sdSpeechState&&window.__sdSpeechState(" + JSONObject.quote(message) + ")");
    }

    private void emitSpeechError(String message) {
        evalJs("window.__sdSpeechError&&window.__sdSpeechError(" + JSONObject.quote(message) + ")");
    }

    private void evalJs(String script) {
        if (webView == null) {
            return;
        }
        runOnUiThread(() -> webView.evaluateJavascript(script, null));
    }

    // ---------------------------------------------------------------- 网页桥

    public class Bridge {
        @JavascriptInterface
        public String platform() {
            return "android";
        }

        /** 网页据此决定显示学生界面还是家长界面。 */
        @JavascriptInterface
        public String role() {
            return Flavor.ROLE;
        }

        @JavascriptInterface
        public String serverUrl() {
            return serverUrl;
        }

        /** 网页切换深色/浅色时，把系统状态栏与导航栏一起改过来。 */
        @JavascriptInterface
        public void applyTheme(final boolean dark) {
            runOnUiThread(() -> {
                // 浅色用固定的品牌深蓝，不能取 R.color.brand_dark（夜间资源里它是 #0F1117）。
                getWindow().setStatusBarColor(dark ? 0xFF0F1117 : 0xFF3546CE);
                getWindow().setNavigationBarColor(dark ? 0xFF171B24 : getColor(R.color.surface));
                int flags = dark ? 0 : View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR;
                getWindow().getDecorView().setSystemUiVisibility(flags);
            });
        }

        @JavascriptInterface
        public void openServerSettings() {
            runOnUiThread(MainActivity.this::openSetup);
        }

        @JavascriptInterface
        public void startSpeech() {
            runOnUiThread(MainActivity.this::startSpeechInternal);
        }

        /** 提前把离线模型解压、加载好，学生进答题页时调用。 */
        @JavascriptInterface
        public void prepareSpeech() {
            runOnUiThread(() -> {
                if (offlineSpeech != null) {
                    offlineSpeech.warmUp();
                }
            });
        }

        /** 翻页或退出答题时停掉正在进行的录音。 */
        @JavascriptInterface
        public void stopSpeech() {
            runOnUiThread(() -> {
                if (offlineSpeech != null) {
                    offlineSpeech.stop();
                }
                recognizing = false;
                clearRecognizerReset();
            });
        }

        @JavascriptInterface
        public void speak(String text, double rate) {
            runOnUiThread(() -> speakInternal(text, (float) rate));
        }

        @JavascriptInterface
        public void stopSpeak() {
            runOnUiThread(() -> {
                pendingSpeech = null;
                if (tts != null) {
                    tts.stop();
                }
            });
        }
    }

    // ---------------------------------------------------------------- 生命周期

    @Override
    protected void onResume() {
        super.onResume();
        if (!waitingMic && webView != null) {
            webView.onResume();
        }
    }

    @Override
    protected void onPause() {
        if (webView != null) {
            webView.onPause();
        }
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        if (offlineSpeech != null) {
            offlineSpeech.release();
            offlineSpeech = null;
        }
        mainHandler.removeCallbacksAndMessages(null);
        if (tts != null) {
            tts.stop();
            tts.shutdown();
            tts = null;
        }
        if (recognizer != null) {
            recognizer.destroy();
            recognizer = null;
        }
        if (webView != null) {
            ViewGroup parent = (ViewGroup) webView.getParent();
            if (parent != null) {
                parent.removeView(webView);
            }
            webView.destroy();
            webView = null;
        }
        super.onDestroy();
    }
}
