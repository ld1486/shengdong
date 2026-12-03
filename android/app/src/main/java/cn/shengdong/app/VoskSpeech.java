package cn.shengdong.app;

import android.content.Context;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import org.json.JSONObject;
import org.vosk.Model;
import org.vosk.Recognizer;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.util.zip.ZipEntry;
import java.util.zip.ZipInputStream;

/**
 * 内置离线英文语音识别（Vosk + 小模型）。
 *
 * 原先走系统 SpeechRecognizer，但国内 ROM 的识别引擎基本都是云端的：
 * 没有 Google 服务时一律返回 ERROR_NETWORK，界面上就是“语音识别需要网络”。
 * 这里把录音、解码、识别全放在本机，不联网、也不依赖系统识别服务。
 */
public class VoskSpeech {

    public interface Callback {
        /** 模型就绪，之后随时可以 start()。 */
        void onReady();

        void onResult(String text);

        void onError(String message);

        /** 给页面的状态提示，例如“正在准备离线识别…”。 */
        void onState(String message);
    }

    private static final String TAG = "ShengdongAsr";

    private static final int SAMPLE_RATE = 16000;
    /** 每块约 100ms 的音频。 */
    private static final int BLOCK_BYTES = SAMPLE_RATE / 10 * 2;

    /** 单题录音上限。 */
    private static final int MAX_SPEECH_MS = 20000;
    /** 开口之后连续静音多久算说完。 */
    private static final int TAIL_SILENCE_MS = 1200;
    /** 一直没开口时最多等多久。 */
    private static final int NO_SPEECH_MS = 6000;
    /** 判定“有声音”的能量阈值（16bit RMS）。 */
    private static final int VOICE_RMS = 700;
    /** 累计有声时长超过它才算真的开口，避免咳嗽、碰撞误触发。 */
    private static final int VOICE_TRIGGER_MS = 250;

    private static final String MODEL_ASSET = "model-en-us.zip";
    private static final String MODEL_DIR = "vosk-model-en-us";
    private static final String MODEL_STAMP = "model.version";
    /** 换模型时改这个值，旧解压目录会被重建。 */
    private static final String MODEL_VERSION = "small-en-us-0.15";

    private final Context context;
    private final Callback callback;
    private final Handler main = new Handler(Looper.getMainLooper());

    private Model model;
    private boolean ready;
    private boolean preparing;
    private boolean pendingStart;
    private String failure;

    private volatile boolean running;
    /** 每次 start/stop 自增；旧会话收尾时用它判断回调是否已经过期。 */
    private volatile int session;
    private Thread worker;
    private AudioRecord recorder;

    public VoskSpeech(Context context, Callback callback) {
        this.context = context.getApplicationContext();
        this.callback = callback;
    }

    public boolean isReady() {
        return ready;
    }

    public boolean isPreparing() {
        return preparing;
    }

    /** 上次加载失败的原因；为空表示没失败过。 */
    public String loadFailure() {
        return failure;
    }

    // ------------------------------------------------------------ 模型准备

    /** 后台解压并加载模型。可重复调用，只有第一次真正干活。 */
    public void prepare() {
        if (ready || preparing) {
            return;
        }
        preparing = true;
        Thread t = new Thread(() -> {
            try {
                File dir = ensureModel();
                Model loaded = new Model(dir.getAbsolutePath());
                main.post(() -> {
                    model = loaded;
                    ready = true;
                    preparing = false;
                    failure = null;
                    callback.onReady();
                    if (pendingStart) {
                        pendingStart = false;
                        startInternal();
                    }
                });
            } catch (Throwable ex) {
                Log.e(TAG, "模型加载失败", ex);
                final String reason = ex.getMessage() == null ? ex.getClass().getSimpleName() : ex.getMessage();
                main.post(() -> {
                    preparing = false;
                    pendingStart = false;
                    failure = reason;
                    callback.onError("离线识别模型加载失败，请改用键盘输入英文。");
                });
            }
        }, "sd-vosk-prepare");
        t.setDaemon(true);
        t.start();
    }

    /** 把 assets 里的模型 zip 解压到私有目录，返回模型根目录。 */
    private File ensureModel() throws Exception {
        File base = new File(context.getFilesDir(), MODEL_DIR);
        File stamp = new File(base, MODEL_STAMP);

        if (stamp.isFile() && MODEL_VERSION.equals(readStamp(stamp))) {
            File cached = findModelRoot(base);
            if (cached != null) {
                return cached;
            }
        }

        // 版本不符或首次运行：清空重来，避免半截文件。
        if (base.exists()) {
            deleteTree(base);
        }
        if (!base.mkdirs() && !base.isDirectory()) {
            throw new IllegalStateException("无法创建模型目录");
        }

        try (InputStream raw = context.getAssets().open(MODEL_ASSET);
             ZipInputStream zip = new ZipInputStream(raw)) {
            ZipEntry entry;
            byte[] buffer = new byte[64 * 1024];
            File canonicalBase = base.getCanonicalFile();
            while ((entry = zip.getNextEntry()) != null) {
                if (entry.isDirectory()) {
                    continue;
                }
                File target = new File(base, entry.getName()).getCanonicalFile();
                // 防 zip 路径穿越。
                if (!target.getPath().startsWith(canonicalBase.getPath() + File.separator)) {
                    throw new IllegalStateException("模型包路径非法");
                }
                File parent = target.getParentFile();
                if (parent != null && !parent.isDirectory() && !parent.mkdirs()) {
                    throw new IllegalStateException("无法创建目录：" + parent);
                }
                try (FileOutputStream out = new FileOutputStream(target)) {
                    int read;
                    while ((read = zip.read(buffer)) > 0) {
                        out.write(buffer, 0, read);
                    }
                }
            }
        }

        File root = findModelRoot(base);
        if (root == null) {
            throw new IllegalStateException("模型包内容不完整");
        }
        try (FileOutputStream out = new FileOutputStream(stamp)) {
            out.write(MODEL_VERSION.getBytes("UTF-8"));
        }
        return root;
    }

    /** 模型根目录是包含 am 子目录的那一层（zip 里通常多套一层同名目录）。 */
    private File findModelRoot(File base) {
        File[] children = base.listFiles();
        if (children == null) {
            return null;
        }
        for (File child : children) {
            if (child.isDirectory() && new File(child, "am").isDirectory()) {
                return child;
            }
        }
        return new File(base, "am").isDirectory() ? base : null;
    }

    private static String readStamp(File file) {
        try (InputStream in = new java.io.FileInputStream(file)) {
            byte[] buf = new byte[64];
            int n = in.read(buf);
            return n <= 0 ? "" : new String(buf, 0, n, "UTF-8").trim();
        } catch (Exception ex) {
            return "";
        }
    }

    private static void deleteTree(File file) {
        File[] children = file.listFiles();
        if (children != null) {
            for (File child : children) {
                deleteTree(child);
            }
        }
        //noinspection ResultOfMethodCallIgnored
        file.delete();
    }

    // ------------------------------------------------------------ 录音识别

    public void start() {
        if (running) {
            return;
        }
        if (!ready) {
            pendingStart = true;
            callback.onState(preparing ? "正在准备离线识别…" : "正在加载离线识别…");
            prepare();
            return;
        }
        startInternal();
    }

    /** 提前把模型加载好，进答题页时调用可以省掉第一题的等待。 */
    public void warmUp() {
        if (!ready && !preparing) {
            prepare();
        }
    }

    private void startInternal() {
        if (running || !ready || model == null) {
            return;
        }
        running = true;
        final int mySession = ++session;
        worker = new Thread(() -> recordLoop(mySession), "sd-vosk-record");
        worker.setDaemon(true);
        worker.start();
    }

    /** 录音器建不起来（麦克风被别的应用占用等）。 */
    private static final class RecorderUnavailable extends Exception {
        RecorderUnavailable() {
            super("recorder unavailable");
        }
    }

    private void recordLoop(final int mySession) {
        Recognizer recognizer = null;
        AudioRecord record = null;
        String error = null;
        String text = "";
        try {
            int minBuffer = AudioRecord.getMinBufferSize(
                    SAMPLE_RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
            int bufferSize = Math.max(minBuffer * 2, BLOCK_BYTES * 4);

            record = createRecorder(bufferSize);
            if (record == null) {
                throw new RecorderUnavailable();
            }

            recognizer = new Recognizer(model, SAMPLE_RATE);
            recognizer.setWords(false);

            // 同样要带上会话号，否则上一题残留的线程会把状态行改回“请开始说英语…”，
            // 把真正的识别失败提示盖掉。
            main.post(() -> {
                if (mySession == session) {
                    callback.onState("请开始说英语…");
                }
            });
            record.startRecording();
            Log.i(TAG, "开始录音");

            byte[] buffer = new byte[BLOCK_BYTES];
            long startAt = System.currentTimeMillis();
            long lastVoiceAt = startAt;
            int voicedMs = 0;
            boolean heardSpeech = false;

            while (running) {
                long now = System.currentTimeMillis();
                // 先把结束条件判掉：read() 返回 0 时（设备没有音频输入）也必须能按时收尾，
                // 否则会一直空转，状态永远停在“请开始说英语…”。
                if (heardSpeech && now - lastVoiceAt >= TAIL_SILENCE_MS) {
                    break;
                }
                if (!heardSpeech && now - startAt >= NO_SPEECH_MS) {
                    break;
                }
                if (now - startAt >= MAX_SPEECH_MS) {
                    break;
                }

                int read = record.read(buffer, 0, buffer.length);
                if (read <= 0) {
                    if (read == AudioRecord.ERROR_INVALID_OPERATION || read == AudioRecord.ERROR_BAD_VALUE) {
                        error = "录音设备读取失败，请重试。";
                        break;
                    }
                    // 没有数据也别空转烧 CPU。
                    try {
                        Thread.sleep(40);
                    } catch (InterruptedException ex) {
                        Thread.currentThread().interrupt();
                        break;
                    }
                    continue;
                }

                recognizer.acceptWaveForm(buffer, read);

                now = System.currentTimeMillis();
                if (rms(buffer, read) >= VOICE_RMS) {
                    voicedMs += 100;
                    lastVoiceAt = now;
                    if (voicedMs >= VOICE_TRIGGER_MS) {
                        heardSpeech = true;
                    }
                } else {
                    voicedMs = 0;
                }
            }

            if (error == null) {
                text = extractText(recognizer.getFinalResult());
                Log.i(TAG, "录音结束 开口=" + heardSpeech + " 时长=" + (System.currentTimeMillis() - startAt)
                        + "ms 文本=[" + text + "]");
                if (text.isEmpty()) {
                    error = heardSpeech ? "没有听清，请再说一次。" : "没有听到声音，请靠近麦克风重试。";
                }
            }
        } catch (RecorderUnavailable ex) {
            error = "麦克风被占用，请稍后重试。";
        } catch (Throwable ex) {
            Log.e(TAG, "识别过程异常", ex);
            if (error == null) {
                error = "离线识别出错，请重试。";
            }
        } finally {
            running = false;
            if (record != null) {
                try {
                    record.stop();
                } catch (Exception ignored) {
                    // 没开始录音时 stop 会抛，忽略。
                }
                record.release();
            }
            recorder = null;
            if (recognizer != null) {
                try {
                    recognizer.close();
                } catch (Exception ignored) {
                }
            }
        }

        final String result = text;
        final String message = error;
        main.post(() -> {
            // 已经翻页/重新录音，这条结果属于旧会话，丢掉。
            if (mySession != session) {
                return;
            }
            if (message != null) {
                callback.onError(message);
            } else {
                callback.onResult(result);
            }
        });
    }

    private AudioRecord createRecorder(int bufferSize) {
        // VOICE_RECOGNITION 带降噪，识别更稳；个别机型不支持时退回普通麦克风。
        int[] sources = {MediaRecorder.AudioSource.VOICE_RECOGNITION, MediaRecorder.AudioSource.MIC};
        for (int source : sources) {
            try {
                AudioRecord record = new AudioRecord(source, SAMPLE_RATE,
                        AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, bufferSize);
                if (record.getState() == AudioRecord.STATE_INITIALIZED) {
                    recorder = record;
                    return record;
                }
                record.release();
            } catch (Exception ex) {
                Log.w(TAG, "创建录音器失败 source=" + source, ex);
            }
        }
        return null;
    }

    /** 16bit 小端 PCM 的均方根。 */
    private static int rms(byte[] data, int length) {
        int samples = length / 2;
        if (samples <= 0) {
            return 0;
        }
        long sum = 0;
        for (int i = 0; i < samples; i++) {
            int lo = data[i * 2] & 0xFF;
            int hi = data[i * 2 + 1];
            int value = (hi << 8) | lo;
            sum += (long) value * value;
        }
        return (int) Math.sqrt((double) sum / samples);
    }

    /** Vosk 返回 {"text":"..."}，这里只取纯文本。 */
    private static String extractText(String json) {
        if (json == null) {
            return "";
        }
        try {
            JSONObject obj = new JSONObject(json);
            String text = obj.optString("text", "");
            return text == null ? "" : text.trim();
        } catch (Exception ex) {
            return "";
        }
    }

    public void stop() {
        // 让所有在途会话的回调作废。
        session++;
        pendingStart = false;
        running = false;
        AudioRecord record = recorder;
        if (record != null) {
            try {
                record.stop();
            } catch (Exception ignored) {
            }
        }
        Thread t = worker;
        worker = null;
        if (t != null && t != Thread.currentThread()) {
            try {
                t.join(600);
            } catch (InterruptedException ex) {
                Thread.currentThread().interrupt();
            }
        }
    }

    public void release() {
        stop();
        if (model != null) {
            try {
                model.close();
            } catch (Exception ignored) {
            }
            model = null;
        }
        ready = false;
    }

}
