package cn.shengdong.app;

import android.app.Activity;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.view.ViewGroup;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.net.HttpURLConnection;
import java.net.URL;

/** 首次启动或手动切换服务器时的地址配置页。 */
public class SetupActivity extends Activity {

    private EditText input;
    private TextView status;
    private Button connect;
    private boolean busy;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(buildUi());
        input.setText(AppConfig.serverUrl(this));
    }

    private ViewGroup buildUi() {
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(Ui.bg(this));

        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setVerticalScrollBarEnabled(false);
        root.addView(scroll, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        scroll.addView(page, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        page.addView(buildHeader());

        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(Ui.dp(this, 18), 0, Ui.dp(this, 18), Ui.dp(this, 28));
        LinearLayout.LayoutParams bodyParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        bodyParams.topMargin = Ui.dp(this, -30);
        page.addView(body, bodyParams);

        body.addView(buildForm());
        body.addView(buildSteps());
        return root;
    }

    private ViewGroup buildHeader() {
        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.VERTICAL);
        int brand = getColor(R.color.brand);
        // 深色下用纯色，避免亮紫到深底的突兀渐变。
        header.setBackground(Ui.gradient(brand,
                Ui.isNight(this) ? brand : Ui.brandDark(this), 0, this));
        header.setPadding(Ui.dp(this, 26), Ui.dp(this, 40), Ui.dp(this, 26), Ui.dp(this, 58));

        ImageView icon = new ImageView(this);
        icon.setImageResource(R.mipmap.ic_launcher);
        header.addView(icon, new LinearLayout.LayoutParams(Ui.dp(this, 62), Ui.dp(this, 62)));

        TextView name = new TextView(this);
        name.setText(R.string.app_name);
        name.setTextColor(Color.WHITE);
        name.setTextSize(28);
        name.setTypeface(name.getTypeface(), android.graphics.Typeface.BOLD);
        LinearLayout.LayoutParams nameParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        nameParams.topMargin = Ui.dp(this, 12);
        header.addView(name, nameParams);

        TextView subtitle = new TextView(this);
        subtitle.setText(R.string.app_subtitle);
        subtitle.setTextColor(0xCCFFFFFF);
        subtitle.setTextSize(14);
        LinearLayout.LayoutParams subtitleParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        subtitleParams.topMargin = Ui.dp(this, 4);
        header.addView(subtitle, subtitleParams);
        return header;
    }

    private ViewGroup buildForm() {
        LinearLayout card = Ui.card(this, 20);

        TextView title = new TextView(this);
        title.setText(R.string.setup_title);
        title.setTextColor(Ui.ink(this));
        title.setTextSize(17);
        title.setTypeface(title.getTypeface(), android.graphics.Typeface.BOLD);
        card.addView(title);

        TextView label = new TextView(this);
        label.setText(R.string.setup_label);
        label.setTextColor(Ui.muted(this));
        label.setTextSize(13);
        LinearLayout.LayoutParams labelParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        labelParams.topMargin = Ui.dp(this, 18);
        card.addView(label, labelParams);

        input = new EditText(this);
        input.setSingleLine(true);
        input.setHint(R.string.setup_hint);
        input.setHintTextColor(0xFFB7BDCB);
        input.setTextSize(16);
        input.setTextColor(Ui.ink(this));
        input.setBackground(Ui.stroked(Ui.surface(this), Ui.line(this), 12, this));
        input.setPadding(Ui.dp(this, 14), Ui.dp(this, 13), Ui.dp(this, 14), Ui.dp(this, 13));
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        input.setImeOptions(EditorInfo.IME_ACTION_GO);
        input.setOnEditorActionListener((v, actionId, event) -> {
            if (actionId == EditorInfo.IME_ACTION_GO) {
                connect();
                return true;
            }
            return false;
        });
        LinearLayout.LayoutParams inputParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        inputParams.topMargin = Ui.dp(this, 8);
        card.addView(input, inputParams);

        TextView tip = new TextView(this);
        tip.setText(R.string.setup_tip);
        tip.setTextColor(Ui.muted(this));
        tip.setTextSize(12);
        tip.setLineSpacing(Ui.dp(this, 3), 1f);
        LinearLayout.LayoutParams tipParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        tipParams.topMargin = Ui.dp(this, 10);
        card.addView(tip, tipParams);

        connect = Ui.primaryButton(this, getString(R.string.setup_connect));
        connect.setOnClickListener(v -> connect());
        card.addView(connect);

        status = new TextView(this);
        status.setTextSize(13);
        status.setLineSpacing(Ui.dp(this, 3), 1f);
        status.setVisibility(ViewGroup.GONE);
        LinearLayout.LayoutParams statusParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        statusParams.topMargin = Ui.dp(this, 12);
        card.addView(status, statusParams);
        return card;
    }

    private ViewGroup buildSteps() {
        LinearLayout card = Ui.card(this, 20);
        card.setElevation(0);
        card.setBackground(Ui.stroked(Ui.surface(this), Ui.line(this), 18, this));

        TextView steps = new TextView(this);
        steps.setText(R.string.setup_steps);
        steps.setTextColor(Ui.muted(this));
        steps.setTextSize(13);
        steps.setLineSpacing(Ui.dp(this, 5), 1f);
        card.addView(steps);

        TextView footer = new TextView(this);
        footer.setText("登录后也可以在登录页点击“修改”更换服务器地址。");
        footer.setTextColor(0xFF9AA2B4);
        footer.setTextSize(12);
        footer.setLineSpacing(Ui.dp(this, 4), 1f);
        LinearLayout.LayoutParams footerParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        footerParams.topMargin = Ui.dp(this, 12);
        card.addView(footer, footerParams);

        LinearLayout.LayoutParams cardParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        cardParams.topMargin = Ui.dp(this, 14);
        card.setLayoutParams(cardParams);
        return card;
    }

    private void connect() {
        if (busy) {
            return;
        }
        final String base = AppConfig.normalize(input.getText().toString());
        if (base.isEmpty()) {
            showStatus("请填写服务器地址，例如 http://192.168.1.10:5180", Ui.RED);
            input.requestFocus();
            return;
        }
        input.setText(base);
        setBusy(true);
        new Thread(() -> {
            final String error = probe(base);
            runOnUiThread(() -> {
                setBusy(false);
                if (error == null) {
                    AppConfig.saveServerUrl(this, base);
                    showStatus("连接成功：" + base, Ui.GREEN);
                    setResult(RESULT_OK);
                    finish();
                } else {
                    showStatus(error, Ui.RED);
                }
            });
        }).start();
    }

    private String probe(String base) {
        HttpURLConnection connection = null;
        try {
            connection = (HttpURLConnection) new URL(base + "/api/health").openConnection();
            connection.setConnectTimeout(5000);
            connection.setReadTimeout(5000);
            connection.setRequestMethod("GET");
            connection.setRequestProperty("Accept", "application/json");
            int code = connection.getResponseCode();
            if (code == 200) {
                return null;
            }
            return "服务器返回 " + code + "，请确认地址指向声动服务端。";
        } catch (Exception ex) {
            return "连接失败。请确认服务端已启动、手机与电脑在同一 Wi-Fi，并检查地址是否正确。";
        } finally {
            if (connection != null) {
                connection.disconnect();
            }
        }
    }

    private void setBusy(boolean value) {
        busy = value;
        connect.setEnabled(!value);
        connect.setText(value ? R.string.setup_checking : R.string.setup_connect);
        connect.setBackground(Ui.ripple(
                Ui.rounded(value ? 0xFF9C99E8 : Ui.BRAND, 14, this), 0x33FFFFFF));
        connect.setTextColor(value ? 0xE6FFFFFF : Color.WHITE);
        input.setEnabled(!value);
    }

    private void showStatus(String message, int color) {
        status.setText(message);
        status.setTextColor(color);
        status.setVisibility(ViewGroup.VISIBLE);
    }
}
