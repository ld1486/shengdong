package cn.shengdong.app;

import android.content.Context;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.graphics.Color;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.util.TypedValue;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;

/** 与手机端网页一致的配色和少量控件工厂，避免引入 AppCompat 依赖。 */
public final class Ui {

    public static final int BRAND = 0xFF4A61EE;
    public static final int GREEN = 0xFF1E9F7E;
    public static final int RED = 0xFFE95656;

    // 颜色统一从资源取，values-night 里换一套值即可跟随系统深色。
    public static boolean isNight(Context context) {
        return (context.getResources().getConfiguration().uiMode
                & Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES;
    }

    public static int bg(Context context) {
        return context.getColor(R.color.bg);
    }

    public static int surface(Context context) {
        return context.getColor(R.color.surface);
    }

    public static int ink(Context context) {
        return context.getColor(R.color.ink);
    }

    public static int muted(Context context) {
        return context.getColor(R.color.muted);
    }

    public static int line(Context context) {
        return context.getColor(R.color.line);
    }

    public static int brandDark(Context context) {
        return context.getColor(R.color.brand_dark);
    }

    public static int onBrand(Context context) {
        return context.getColor(R.color.on_brand);
    }

    private Ui() {
    }

    public static int dp(Context context, float value) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, value, context.getResources().getDisplayMetrics()));
    }

    public static GradientDrawable rounded(int color, float radiusDp, Context context) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(color);
        drawable.setCornerRadius(dp(context, radiusDp));
        return drawable;
    }

    public static GradientDrawable stroked(int color, int strokeColor, float radiusDp, Context context) {
        GradientDrawable drawable = rounded(color, radiusDp, context);
        drawable.setStroke(dp(context, 1), strokeColor);
        return drawable;
    }

    public static GradientDrawable gradient(int start, int end, float radiusDp, Context context) {
        GradientDrawable drawable = new GradientDrawable(
                GradientDrawable.Orientation.TL_BR, new int[]{start, end});
        drawable.setCornerRadius(dp(context, radiusDp));
        return drawable;
    }

    static Drawable ripple(Drawable content, int color) {
        return new RippleDrawable(ColorStateList.valueOf(color), content, null);
    }

    public static Button primaryButton(Context context, String text) {
        Button button = baseButton(context, text, onBrand(context));
        button.setBackground(ripple(rounded(context.getColor(R.color.brand), 14, context), 0x33FFFFFF));
        return button;
    }

    public static Button secondaryButton(Context context, String text) {
        Button button = baseButton(context, text, context.getColor(R.color.brand));
        button.setBackground(ripple(stroked(surface(context), line(context), 14, context), 0x114A61EE));
        return button;
    }

    private static Button baseButton(Context context, String text, int textColor) {
        Button button = new Button(context);
        button.setText(text);
        button.setAllCaps(false);
        button.setTextSize(16);
        button.setTextColor(textColor);
        button.setTypeface(button.getTypeface(), android.graphics.Typeface.BOLD);
        button.setMinHeight(0);
        button.setMinimumHeight(0);
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setPadding(dp(context, 18), dp(context, 14), dp(context, 18), dp(context, 14));
        button.setStateListAnimator(null);
        button.setElevation(0);
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, dp(context, 52));
        params.topMargin = dp(context, 14);
        button.setLayoutParams(params);
        return button;
    }

    /** 白色圆角卡片容器。 */
    public static LinearLayout card(Context context, int paddingDp) {
        LinearLayout card = new LinearLayout(context);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(rounded(surface(context), 20, context));
        card.setElevation(dp(context, 5));
        card.setPadding(dp(context, paddingDp), dp(context, paddingDp),
                dp(context, paddingDp), dp(context, paddingDp));
        return card;
    }

    public static void hide(View view) {
        if (view != null) {
            view.setVisibility(View.GONE);
        }
    }

    public static void show(View view) {
        if (view != null) {
            view.setVisibility(View.VISIBLE);
        }
    }
}
