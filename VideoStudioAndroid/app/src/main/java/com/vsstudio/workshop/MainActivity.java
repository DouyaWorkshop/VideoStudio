package com.vsstudio.workshop;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Bitmap;
import android.media.MediaMetadataRetriever;
import android.media.Ringtone;
import android.media.RingtoneManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.content.SharedPreferences;
import android.graphics.drawable.GradientDrawable;
import android.provider.MediaStore;
import android.view.View;
import android.view.ViewGroup;
import java.util.ArrayList;
import java.util.List;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Spinner;
import android.widget.Switch;
import android.widget.TextView;

import com.arthenica.ffmpegkit.FFmpegKit;
import com.arthenica.ffmpegkit.FFmpegSession;
import com.arthenica.ffmpegkit.FFmpegSessionCompleteCallback;
import com.arthenica.ffmpegkit.LogCallback;
import com.arthenica.ffmpegkit.ReturnCode;
import com.arthenica.ffmpegkit.Statistics;
import com.arthenica.ffmpegkit.StatisticsCallback;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;

public class MainActivity extends Activity {

    private static final int REQ_PICK = 101;
    private static final int REQ_PERM = 102;
    private static final int REQ_PICK_WM = 103;

    // 输出帧率档位（0 = 原帧率，-1 = 自定义），索引与 Spinner 顺序一致
    private static final double[] FPS_VALUES = {0, 60, 90, 120, 144, 165, 185, 240, 360, -1};
    private static final int MAX_FPS = 360;

    // 手动码率档位（kbps），0 = 自动
    private static final int[] BITRATE_VALUES = {0, 10000, 20000, 30000, 50000, 80000, 100000, 150000, 200000, 240000};
    // 处理范围（秒），0 = 完整，-1 = 自定义片段
    private static final int[] RANGE_SECONDS = {0, 3, 5, 10, 30, -1};
    // 编码格式 / 画质 / 插帧质量 档位（索引与 Spinner 顺序一致）
    private static final String[] CODEC_LABELS = {"H.264 · 兼容性最好", "H.265 / HEVC · 体积更小"};
    private static final String[] QUALITY_LABELS = {"高画质（推荐）", "均衡（更快更小）", "极致（体积最大）"};
    private static final String[] FPS_Q_LABELS = {"标准 · 运动补偿", "高精度 · 运动补偿+", "极速 · 帧混合（推荐）"};
    // 输出格式：0 MP4 1 MKV 2 MOV 3 WebM 4 GIF 5 MP3 6 AVI
    private static final String[] FORMAT_LABELS = {"MP4（通用）", "MKV", "MOV", "WebM", "GIF 动图", "MP3 音频", "AVI"};
    private static final String[] FORMAT_EXT = {"mp4", "mkv", "mov", "webm", "gif", "mp3", "avi"};

    // 配色
    private static final int C_BG = Color.parseColor("#0B0E13");
    private static final int C_CARD = Color.parseColor("#171E29");
    private static final int C_TEXT = Color.parseColor("#F2F5F8");
    private static final int C_SUB = Color.parseColor("#8E99A8");
    private static int C_ACCENT = Color.parseColor("#3FD9A9");
    private static final int C_TRACK = Color.parseColor("#2A3442");
    private static final int[] ACCENT_CHOICES = {
            Color.parseColor("#3FD9A9"), Color.parseColor("#3B82F6"),
            Color.parseColor("#22D3EE"), Color.parseColor("#8B5CF6"),
            Color.parseColor("#F59E0B"), Color.parseColor("#EC4899")
    };

    // 控件：选片 / 输出
    private Button pickBtn;
    private ImageView thumbView;
    private TextView infoLabel;
    private Spinner formatSpinner;
    private Spinner resSpinner;
    private Spinner fpsSpinner;
    private Spinner fpsQualitySpinner;
    private Spinner hdrSpinner;
    private Spinner rangeSpinner;
    private Spinner bitrateSpinner;
    private Spinner codecSpinner;
    private Spinner qualitySpinner;
    // 自定义帧率（fpsSpinner 选「自定义帧率…」时生效）
    private double customFps = 60;
    // 黑白影调：0 关 1 普通 2 淡 3 黑得狠 4 最浓 5 老电影 6 老照片发黄
    private Spinner graySpinner;
    // 字幕 / 水印
    private EditText subtitleEdit;
    private Spinner subtitlePosSpinner;
    private Button wmPickBtn;
    private Button wmClearBtn;
    private TextView wmNameLabel;
    private Spinner wmPosSpinner;
    private SeekBar wmScaleSeek;
    private TextView wmScaleVal;
    private SeekBar wmOpacitySeek;
    private TextView wmOpacityVal;
    private File wmFile;
    // 自定义片段起止（秒），仅范围选“自定义”时生效
    private double customStart = 0;
    private double customEnd = 0;

    // 片段预览轮播
    private ImageView customPreview;
    private final List<Bitmap> playFrames = new ArrayList<>();
    private int playIndex = 0;
    private boolean previewing = false;
    private final Runnable playStep = new Runnable() {
        @Override
        public void run() {
            if (!previewing || playFrames.isEmpty()) return;
            if (playIndex >= playFrames.size()) { stopCustomPreview(); return; }
            customPreview.setImageBitmap(playFrames.get(playIndex));
            playIndex++;
            main.postDelayed(this, 120);
        }
    };

    // 画面剪辑
    private Spinner rotateSpinner;
    private Spinner flipSpinner;
    private SeekBar cropSeek;
    private TextView cropVal;
    private SeekBar speedSeek;
    private TextView speedVal;
    private Switch reverseSwitch;

    // 模糊 / 锐化
    private Spinner blurModeSpinner;
    private SeekBar blurSeek;
    private TextView blurVal;
    private SeekBar angleSeek;
    private TextView angleVal;
    private Switch sharpSwitch;
    private SeekBar sharpSeek;
    private TextView sharpVal;

    // 音频
    private Spinner audioModeSpinner;
    private Spinner presetSpinner;
    private SeekBar volSeek;
    private TextView volVal;
    private LinearLayout manualGroup;
    private SeekBar denSeek;
    private TextView denVal;
    private SeekBar bassSeek;
    private TextView bassVal;
    private SeekBar trebSeek;
    private TextView trebVal;
    private SeekBar compSeek;
    private TextView compVal;
    private SeekBar loudSeek;
    private TextView loudVal;

    // 运行区
    private Button runBtn;
    private ProgressBar progressBar;
    private TextView statusLabel;

    // 视频信息
    private Uri inputUri;
    private File inputFile;
    private File outputFile;
    private int srcW = 0;
    private int srcH = 0;
    private double srcFps = 30.0;
    private double totalDurationSec = 0;
    private String codecText = "";
    private long sizeBytes = 0;
    private boolean hasAudio = false;
    private int outFormatIdx = 0;

    private final StringBuilder logBuf = new StringBuilder();
    private final Handler main = new Handler(Looper.getMainLooper());
    private boolean working = false;
    // 启动时恢复上次参数会触发下拉框监听，这时别弹「自定义片段/自定义帧率」对话框
    private boolean loadingPrefs = false;

    private SharedPreferences sp;
    private LinearLayout mainPanel, settingsPanel;
    private Button navProcessBtn, navSettingsBtn;
    private Switch rememberSwitch, cleanExitSwitch, beepSwitch;
    private Spinner threadSpinner;
    private int accentIdx = 0;
    private int threadIdx = 0;
    private static final int[] THREAD_CHOICES = {0, 2, 4, 8};
    private LinearLayout root;
    private final List<View> accentBars = new ArrayList<>();
    private final List<SeekBar> accentSeeks = new ArrayList<>();

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setTheme(R.style.Theme_Workshop);

        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(C_BG);
        scroll.setFillViewport(true);

        root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(C_BG);
        int pad = dp(16);
        root.setPadding(pad, pad, pad, pad);
        scroll.addView(root);

        // 标题
        LinearLayout head = new LinearLayout(this);
        head.setOrientation(LinearLayout.HORIZONTAL);
        View bar = new View(this);
        LinearLayout.LayoutParams bp = new LinearLayout.LayoutParams(dp(5), dp(22));
        bp.rightMargin = dp(12);
        bar.setLayoutParams(bp);
        bar.setBackgroundColor(C_ACCENT);
        LinearLayout headText = new LinearLayout(this);
        headText.setOrientation(LinearLayout.VERTICAL);
        TextView title = new TextView(this);
        title.setText("超清视频工坊");
        title.setTextColor(C_TEXT);
        title.setTextSize(26);
        title.setTypeface(title.getTypeface(), android.graphics.Typeface.BOLD);
        TextView sub = new TextView(this);
        sub.setText("100% 本地处理 · 视频不上传");
        sub.setTextColor(C_SUB);
        sub.setTextSize(12);
        sub.setPadding(0, dp(3), 0, 0);
        headText.addView(title);
        headText.addView(sub);
        head.addView(bar);
        head.addView(headText);
        View headSpacer = new View(this);
        headSpacer.setLayoutParams(new LinearLayout.LayoutParams(0, dp(1), 1f));
        head.addView(headSpacer);
        navSettingsBtn = makeButton("⚙", false);
        LinearLayout.LayoutParams gearLp = new LinearLayout.LayoutParams(dp(40), dp(36));
        navSettingsBtn.setLayoutParams(gearLp);
        navSettingsBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { showPanel(false); }
        });
        head.addView(navSettingsBtn);
        head.setPadding(0, dp(6), 0, dp(18));
        root.addView(head);

        mainPanel = new LinearLayout(this);
        mainPanel.setOrientation(LinearLayout.VERTICAL);
        settingsPanel = new LinearLayout(this);
        settingsPanel.setOrientation(LinearLayout.VERTICAL);
        settingsPanel.setVisibility(View.GONE);
        root.addView(mainPanel);
        root.addView(settingsPanel);

        // ---- 卡片：选择视频 ----
        LinearLayout card1 = card();
        pickBtn = makeButton("选择视频", false);
        pickBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { pickVideo(); }
        });
        card1.addView(pickBtn);

        thumbView = new ImageView(this);
        thumbView.setVisibility(View.GONE);
        thumbView.setScaleType(ImageView.ScaleType.CENTER_CROP);
        thumbView.setBackgroundColor(Color.BLACK);
        LinearLayout.LayoutParams thumbLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, dp(180));
        thumbLp.topMargin = dp(12);
        thumbView.setLayoutParams(thumbLp);
        card1.addView(thumbView);

        infoLabel = new TextView(this);
        infoLabel.setText("还没选视频");
        infoLabel.setTextColor(C_SUB);
        infoLabel.setTextSize(13);
        infoLabel.setPadding(0, dp(12), 0, dp(4));
        infoLabel.setLineSpacing(dp(2), 1f);
        card1.addView(infoLabel);
        mainPanel.addView(card1);

        // ---- 卡片：输出设置 ----
        LinearLayout card2 = card();
        card2.addView(cardTitle("输出设置"));

        card2.addView(label("输出格式"));
        formatSpinner = makeSpinner(FORMAT_LABELS);
        card2.addView(formatSpinner);
        card2.addView(label("编码格式"));
        codecSpinner = makeSpinner(CODEC_LABELS);
        card2.addView(codecSpinner);
        card2.addView(label("编码画质"));
        qualitySpinner = makeSpinner(QUALITY_LABELS);
        card2.addView(qualitySpinner);
        card2.addView(label("输出分辨率"));
        resSpinner = makeSpinner(new String[]{"原分辨率", "1080P · 1920×1080", "2K · 2560×1440", "4K UHD · 3840×2160", "8K UHD · 7680×4320"});
        card2.addView(resSpinner);
        card2.addView(label("输出帧率"));
        fpsSpinner = makeSpinner(new String[]{"原帧率", "60 帧", "90 帧", "120 帧", "144 帧", "165 帧", "185 帧", "240 帧", "360 帧", "自定义帧率…"});
        card2.addView(fpsSpinner);
        card2.addView(label("插帧方式"));
        fpsQualitySpinner = makeSpinner(FPS_Q_LABELS);
        fpsQualitySpinner.setSelection(2);
        card2.addView(fpsQualitySpinner);
        card2.addView(label("HDR 观感"));
        hdrSpinner = makeSpinner(new String[]{"关闭（普通 SDR）", "通透增强（推荐）", "强效通透（高饱和）", "HDR10 真 HDR（较慢）"});
        card2.addView(hdrSpinner);
        card2.addView(label("处理范围"));
        rangeSpinner = makeSpinner(new String[]{"完整视频", "仅前 3 秒（快速测试）", "仅前 5 秒", "仅前 10 秒", "仅前 30 秒", "自定义片段（起止时间）"});
        card2.addView(rangeSpinner);
        card2.addView(label("视频码率"));
        bitrateSpinner = makeSpinner(new String[]{"自动 · 按规格", "10 Mbps · 省空间", "20 Mbps · 均衡", "30 Mbps · 流畅", "50 Mbps · 高码率", "80 Mbps", "100 Mbps", "150 Mbps", "200 Mbps", "240 Mbps · 极限"});
        card2.addView(bitrateSpinner);
        mainPanel.addView(card2);

        // ---- 卡片：画面剪辑 ----
        LinearLayout card3 = card();
        card3.addView(cardTitle("画面剪辑"));
        card3.addView(label("旋转"));
        rotateSpinner = makeSpinner(new String[]{"不旋转", "顺时针 90°", "180°", "270°"});
        card3.addView(rotateSpinner);
        card3.addView(label("镜像翻转"));
        flipSpinner = makeSpinner(new String[]{"无", "水平镜像", "垂直翻转", "上下左右翻转"});
        card3.addView(flipSpinner);

        card3.addView(label("裁剪缩放（中心放大裁剪）"));
        cropSeek = makeSeek(100, 100);
        cropVal = valueText("100%");
        card3.addView(cropSeek);
        card3.addView(cropVal);

        card3.addView(label("变速"));
        speedSeek = makeSeek(200, 100);
        speedVal = valueText("100%");
        card3.addView(speedSeek);
        card3.addView(speedVal);

        reverseSwitch = new Switch(this);
        reverseSwitch.setText("倒放（整段反向，较占内存）");
        styleSwitch(reverseSwitch);
        card3.addView(reverseSwitch);
        mainPanel.addView(card3);

        // ---- 卡片：动态模糊 / 锐化 ----
        LinearLayout card4 = card();
        card4.addView(cardTitle("动态模糊 · 锐化"));
        card4.addView(label("模糊方式"));
        blurModeSpinner = makeSpinner(new String[]{"关闭", "时间模糊（快门拖影）", "方向模糊（拉伸）"});
        card4.addView(blurModeSpinner);

        card4.addView(label("模糊强度"));
        blurSeek = makeSeek(100, 60);
        blurVal = valueText("60%");
        card4.addView(blurSeek);
        card4.addView(blurVal);

        card4.addView(label("方向角度（仅方向模糊）"));
        angleSeek = makeSeek(360, 0);
        angleVal = valueText("0° 水平");
        card4.addView(angleSeek);
        card4.addView(angleVal);

        sharpSwitch = new Switch(this);
        sharpSwitch.setText("锐化增强");
        styleSwitch(sharpSwitch);
        card4.addView(sharpSwitch);
        card4.addView(label("锐化强度"));
        sharpSeek = makeSeek(100, 55);
        sharpVal = valueText("55");
        card4.addView(sharpSeek);
        card4.addView(sharpVal);
        mainPanel.addView(card4);

        // ---- 卡片：黑白影调 · 字幕 · 水印 ----
        LinearLayout card45 = card();
        card45.addView(cardTitle("黑白影调 · 字幕 · 水印"));
        card45.addView(label("黑白风格"));
        graySpinner = makeSpinner(new String[]{
                "关闭（原色）", "黑白 · 普通", "黑白 · 淡（高级灰）", "黑白 · 黑得狠",
                "黑白 · 最浓", "黑白 · 老电影", "老照片 · 发黄"});
        card45.addView(graySpinner);

        card45.addView(label("字幕文字（留空 = 不加字幕）"));
        subtitleEdit = new EditText(this);
        subtitleEdit.setHint("例如：超清视频工坊 · 4K 120 帧");
        subtitleEdit.setTextColor(C_TEXT);
        subtitleEdit.setHintTextColor(C_SUB);
        subtitleEdit.setTextSize(15);
        card45.addView(subtitleEdit);
        card45.addView(label("字幕位置"));
        subtitlePosSpinner = makeSpinner(new String[]{"左上角", "右上角", "正中间", "左下角", "右下角"});
        subtitlePosSpinner.setSelection(3);
        card45.addView(subtitlePosSpinner);

        card45.addView(label("水印图片（透明底 PNG 最合适）"));
        wmNameLabel = new TextView(this);
        wmNameLabel.setText("未选水印");
        wmNameLabel.setTextColor(C_SUB);
        wmNameLabel.setTextSize(12);
        wmNameLabel.setPadding(0, 0, 0, dp(8));
        card45.addView(wmNameLabel);
        LinearLayout wmRow = new LinearLayout(this);
        wmRow.setOrientation(LinearLayout.HORIZONTAL);
        wmPickBtn = makeButton("选择水印图片", false);
        wmPickBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { pickWatermark(); }
        });
        wmRow.addView(wmPickBtn);
        wmClearBtn = makeButton("去掉水印", false);
        LinearLayout.LayoutParams wclp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        wclp.leftMargin = dp(10);
        wmClearBtn.setLayoutParams(wclp);
        wmClearBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                wmFile = null;
                wmNameLabel.setText("未选水印");
            }
        });
        wmRow.addView(wmClearBtn);
        card45.addView(wmRow);

        card45.addView(label("水印位置"));
        wmPosSpinner = makeSpinner(new String[]{"左上角", "右上角", "正中间", "左下角", "右下角"});
        wmPosSpinner.setSelection(1);
        card45.addView(wmPosSpinner);
        card45.addView(label("水印大小（占画面宽的比例，最小 10%）"));
        wmScaleSeek = makeSeek(60, 20);
        wmScaleVal = valueText("20%");
        card45.addView(wmScaleSeek);
        card45.addView(wmScaleVal);
        card45.addView(label("水印不透明度"));
        wmOpacitySeek = makeSeek(100, 85);
        wmOpacityVal = valueText("85%");
        card45.addView(wmOpacitySeek);
        card45.addView(wmOpacityVal);
        mainPanel.addView(card45);

        // ---- 卡片：音频 ----
        LinearLayout card5 = card();
        card5.addView(cardTitle("音频调节"));
        card5.addView(label("音频模式"));
        audioModeSpinner = makeSpinner(new String[]{
                "关闭（原声 · 不加工）", "音频超分 · AAC 320k（增强）", "无损 · FLAC 32bit/96kHz（Hi-Res）",
                "无损 · FLAC 32bit/192kHz（母带）", "母带精修 · 降噪+压限+响度", "手动 · 滑块调节",
                "杜比 5.1 · E-AC-3 640k（B站杜比音效）"});
        card5.addView(audioModeSpinner);
        card5.addView(label("音效预设"));
        presetSpinner = makeSpinner(new String[]{
                "无", "3D 环绕", "超重低音", "浴室", "音乐厅", "听筒", "钢琴", "流行时尚", "蓝调", "清澈人声"});
        card5.addView(presetSpinner);
        card5.addView(label("音量"));
        volSeek = makeSeek(100, 50);
        volVal = valueText("中性 0dB");
        card5.addView(volSeek);
        card5.addView(volVal);

        // 手动精修滑块组（仅手动模式显示）
        manualGroup = new LinearLayout(this);
        manualGroup.setOrientation(LinearLayout.VERTICAL);
        manualGroup.setVisibility(View.GONE);
        manualGroup.addView(label("降噪"));
        denSeek = makeSeek(100, 0);
        denVal = valueText("0%");
        manualGroup.addView(denSeek);
        manualGroup.addView(denVal);
        manualGroup.addView(label("低音"));
        bassSeek = makeSeek(100, 50);
        bassVal = valueText("中性");
        manualGroup.addView(bassSeek);
        manualGroup.addView(bassVal);
        manualGroup.addView(label("高音"));
        trebSeek = makeSeek(100, 50);
        trebVal = valueText("中性");
        manualGroup.addView(trebSeek);
        manualGroup.addView(trebVal);
        manualGroup.addView(label("压缩"));
        compSeek = makeSeek(100, 0);
        compVal = valueText("0%");
        manualGroup.addView(compSeek);
        manualGroup.addView(compVal);
        manualGroup.addView(label("响度"));
        loudSeek = makeSeek(100, 50);
        loudVal = valueText("50");
        manualGroup.addView(loudSeek);
        manualGroup.addView(loudVal);
        card5.addView(manualGroup);
        mainPanel.addView(card5);

        // ---- 卡片：处理 ----
        LinearLayout card6 = card();
        runBtn = makeButton("开始处理", true);
        runBtn.setEnabled(false);
        runBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { runProcess(); }
        });
        card6.addView(runBtn);

        progressBar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progressBar.setMax(100);
        progressBar.setProgress(0);
        progressBar.setProgressTintList(ColorStateList.valueOf(C_ACCENT));
        progressBar.setPadding(0, dp(14), 0, dp(4));
        card6.addView(progressBar);

        statusLabel = new TextView(this);
        statusLabel.setText("");
        statusLabel.setTextColor(C_ACCENT);
        statusLabel.setTextSize(13);
        statusLabel.setPadding(0, dp(10), 0, 0);
        statusLabel.setLineSpacing(dp(2), 1f);
        card6.addView(statusLabel);
        mainPanel.addView(card6);

        setContentView(scroll);

        bindSeek(cropSeek, cropVal, "%");
        bindSeek(speedSeek, speedVal, "%");
        bindSeek(blurSeek, blurVal, "%");
        bindAngle(angleSeek, angleVal);
        bindSeek(sharpSeek, sharpVal, "");
        bindVol(volSeek, volVal);
        bindSeek(denSeek, denVal, "%");
        bindNeutral(bassSeek, bassVal);
        bindNeutral(trebSeek, trebVal);
        bindSeek(compSeek, compVal, "%");
        bindSeek(loudSeek, loudVal, "");
        bindSeek(wmScaleSeek, wmScaleVal, "%");
        bindSeek(wmOpacitySeek, wmOpacityVal, "%");

        audioModeSpinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override
            public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                manualGroup.setVisibility(position == 5 ? View.VISIBLE : View.GONE);
            }
            @Override
            public void onNothingSelected(AdapterView<?> parent) { }
        });

        rangeSpinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override
            public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                if (position == 5 && !loadingPrefs) askCustomRange();
            }
            @Override
            public void onNothingSelected(AdapterView<?> parent) { }
        });

        fpsSpinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override
            public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                if (position == 9 && !loadingPrefs) askCustomFps();
            }
            @Override
            public void onNothingSelected(AdapterView<?> parent) { }
        });

        buildSettingsPanel();

        sp = getSharedPreferences("ws", MODE_PRIVATE);
        loadPrefs();

        if (!hasReadPermission()) {
            requestPermissions(neededPermissions(), REQ_PERM);
        }
    }

    private void showPanel(boolean main) {
        mainPanel.setVisibility(main ? View.VISIBLE : View.GONE);
        settingsPanel.setVisibility(main ? View.GONE : View.VISIBLE);
    }

    private void buildSettingsPanel() {
        Button backBtn = makeButton("← 返回处理", false);
        backBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { showPanel(true); }
        });
        settingsPanel.addView(backBtn);

        // ---------- 外观卡片 ----------
        LinearLayout cardLook = card();
        cardLook.addView(cardTitle("外观 · 强调色"));
        LinearLayout swatchRow = new LinearLayout(this);
        swatchRow.setOrientation(LinearLayout.HORIZONTAL);
        for (int i = 0; i < ACCENT_CHOICES.length; i++) {
            final int idx = i;
            View sw = new View(this);
            LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(dp(44), dp(44));
            slp.rightMargin = dp(12);
            sw.setLayoutParams(slp);
            sw.setBackgroundColor(ACCENT_CHOICES[i]);
            sw.setOnClickListener(new View.OnClickListener() {
                @Override
                public void onClick(View v) {
                    accentIdx = idx;
                    C_ACCENT = ACCENT_CHOICES[idx];
                    if (sp != null) sp.edit().putInt("accentIdx", idx).apply();
                    refreshAccent();
                    statusLabel.setText("主题色已应用");
                }
            });
            swatchRow.addView(sw);
        }
        cardLook.addView(swatchRow);
        TextView lookHint = new TextView(this);
        lookHint.setText("外观模式：深色（浅色模式后续版本提供）");
        lookHint.setTextColor(C_SUB);
        lookHint.setTextSize(12);
        cardLook.addView(lookHint);
        settingsPanel.addView(cardLook);

        // ---------- 处理偏好卡片 ----------
        LinearLayout cardPref = card();
        cardPref.addView(cardTitle("处理偏好"));

        rememberSwitch = new Switch(this);
        rememberSwitch.setText("记住上次使用的参数");
        rememberSwitch.setTextColor(C_TEXT);
        cardPref.addView(rememberSwitch);

        cleanExitSwitch = new Switch(this);
        cleanExitSwitch.setText("离开时自动清理临时文件");
        cleanExitSwitch.setTextColor(C_TEXT);
        cardPref.addView(cleanExitSwitch);

        beepSwitch = new Switch(this);
        beepSwitch.setText("处理完成后播放提示音");
        beepSwitch.setTextColor(C_TEXT);
        beepSwitch.setChecked(true);
        cardPref.addView(beepSwitch);

        Button clearBtn = makeButton("立即清理临时文件", false);
        clearBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { clearTempFiles(); }
        });
        cardPref.addView(clearBtn);

        Button resetBtn = makeButton("重置效果到默认", false);
        resetBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) { resetEffects(); }
        });
        cardPref.addView(resetBtn);
        settingsPanel.addView(cardPref);

        // ---------- 高级卡片 ----------
        LinearLayout cardAdv = card();
        cardAdv.addView(cardTitle("高级"));
        TextView advLabel = new TextView(this);
        advLabel.setText("编码线程");
        advLabel.setTextColor(C_SUB);
        advLabel.setTextSize(12);
        cardAdv.addView(advLabel);
        threadSpinner = makeSpinner(new String[]{"自动（推荐）", "2 线程", "4 线程", "8 线程"});
        threadSpinner.setSelection(threadIdx);
        threadSpinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override
            public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                threadIdx = position;
            }
            @Override
            public void onNothingSelected(AdapterView<?> parent) { }
        });
        cardAdv.addView(threadSpinner);
        settingsPanel.addView(cardAdv);

        // ---------- 关于卡片 ----------
        LinearLayout cardAbout = card();
        cardAbout.addView(cardTitle("关于"));
        TextView about = new TextView(this);
        about.setText("超清视频工坊 v2.08 · 本地处理，视频不上传\n动态模糊 · 8K 超清重制 · 最高 360 帧/自定义帧率 · HDR 高动态\n黑白影调 6 档 · 字幕 · 水印 · 杜比 5.1\n成片保存在 Movies/VideoStudioAndroid");
        about.setTextColor(C_SUB);
        about.setTextSize(13);
        about.setLineSpacing(dp(2), 1f);
        cardAbout.addView(about);

        TextView author = new TextView(this);
        author.setText("作者主页 · 点我前往 B站");
        author.setTextColor(C_ACCENT);
        author.setTextSize(13);
        author.setPadding(0, dp(10), 0, 0);
        author.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                try {
                    Intent i = new Intent(Intent.ACTION_VIEW,
                            Uri.parse("https://space.bilibili.com/3546930781096213"));
                    startActivity(i);
                } catch (Exception ignored) { }
            }
        });
        cardAbout.addView(author);
        settingsPanel.addView(cardAbout);
    }

    private void clearTempFiles() {
        File dir = getFilesDir();
        File[] files = dir.listFiles();
        int n = 0;
        if (files != null) {
            for (File f : files) {
                String name = f.getName();
                if (name.startsWith("in_") || name.startsWith("out_") || name.startsWith("wm_") || name.equals("last_error.txt")) {
                    if (f.delete()) n++;
                }
            }
        }
        statusLabel.setText("已清理 " + n + " 个临时文件");
    }

    // 把画面/音频所有效果滑块、开关、下拉回到默认中性档
    private void resetEffects() {
        rotateSpinner.setSelection(0);
        flipSpinner.setSelection(0);
        cropSeek.setProgress(100);
        speedSeek.setProgress(100);
        reverseSwitch.setChecked(false);
        blurModeSpinner.setSelection(0);
        blurSeek.setProgress(60);
        angleSeek.setProgress(0);
        sharpSwitch.setChecked(false);
        sharpSeek.setProgress(55);
        audioModeSpinner.setSelection(0);
        presetSpinner.setSelection(0);
        volSeek.setProgress(50);
        denSeek.setProgress(0);
        bassSeek.setProgress(50);
        trebSeek.setProgress(50);
        compSeek.setProgress(0);
        loudSeek.setProgress(50);
        graySpinner.setSelection(0);
        subtitleEdit.setText("");
        subtitlePosSpinner.setSelection(3);
        wmFile = null;
        wmNameLabel.setText("未选水印");
        wmPosSpinner.setSelection(1);
        wmScaleSeek.setProgress(20);
        wmScaleVal.setText("20%");
        wmOpacitySeek.setProgress(85);
        wmOpacityVal.setText("85%");
    }

    private int pi(String k, int def) { return sp.getInt(k, def); }

    private void loadPrefs() {
        loadingPrefs = true;
        rememberSwitch.setChecked(sp.getBoolean("remember", true));
        cleanExitSwitch.setChecked(sp.getBoolean("cleanTempExit", true));
        if (beepSwitch != null) beepSwitch.setChecked(sp.getBoolean("beep", true));
        accentIdx = pi("accentIdx", 0);
        if (accentIdx >= 0 && accentIdx < ACCENT_CHOICES.length) C_ACCENT = ACCENT_CHOICES[accentIdx];
        formatSpinner.setSelection(pi("formatIdx", 0));
        codecSpinner.setSelection(pi("codecIdx", 0));
        qualitySpinner.setSelection(pi("qualityIdx", 1));
        fpsQualitySpinner.setSelection(pi("fpsQualityIdx", 2));
        resSpinner.setSelection(pi("resIdx", 0));
        fpsSpinner.setSelection(pi("fpsIdx", 0));
        hdrSpinner.setSelection(pi("hdrIdx", 1));
        rangeSpinner.setSelection(pi("rangeIdx", 0));
        bitrateSpinner.setSelection(pi("bitrateIdx", 0));
        rotateSpinner.setSelection(pi("rotIdx", 0));
        flipSpinner.setSelection(pi("flipIdx", 0));
        cropSeek.setProgress(pi("cropPct", 100));
        speedSeek.setProgress(pi("speedPct", 100));
        reverseSwitch.setChecked(sp.getBoolean("reverse", false));
        blurModeSpinner.setSelection(pi("blurMode", 0));
        blurSeek.setProgress(pi("blurStrength", 60));
        angleSeek.setProgress(pi("angle", 0));
        sharpSwitch.setChecked(sp.getBoolean("sharpOn", false));
        sharpSeek.setProgress(pi("sharpVal", 55));
        audioModeSpinner.setSelection(pi("audioMode", 0));
        presetSpinner.setSelection(pi("preset", 0));
        volSeek.setProgress(pi("vol", 50));
        denSeek.setProgress(pi("den", 0));
        bassSeek.setProgress(pi("bass", 50));
        trebSeek.setProgress(pi("treb", 50));
        compSeek.setProgress(pi("comp", 0));
        loudSeek.setProgress(pi("loud", 50));
        graySpinner.setSelection(pi("grayIdx", 0));
        subtitleEdit.setText(sp.getString("subText", ""));
        subtitlePosSpinner.setSelection(pi("subPos", 3));
        wmPosSpinner.setSelection(pi("wmPos", 1));
        wmScaleSeek.setProgress(pi("wmScale", 20));
        wmOpacitySeek.setProgress(pi("wmOpacity", 85));
        wmScaleVal.setText(wmScaleSeek.getProgress() + "%");
        wmOpacityVal.setText(wmOpacitySeek.getProgress() + "%");
        loadingPrefs = false;
    }

    private void savePrefs() {
        SharedPreferences.Editor e = sp.edit();
        e.putBoolean("cleanTempExit", cleanExitSwitch.isChecked());
        if (beepSwitch != null) e.putBoolean("beep", beepSwitch.isChecked());
        e.putInt("accentIdx", accentIdx);
        e.putBoolean("remember", rememberSwitch.isChecked());
        if (!rememberSwitch.isChecked()) { e.apply(); return; }
        e.putInt("formatIdx", formatSpinner.getSelectedItemPosition());
        e.putInt("codecIdx", codecSpinner.getSelectedItemPosition());
        e.putInt("qualityIdx", qualitySpinner.getSelectedItemPosition());
        e.putInt("fpsQualityIdx", fpsQualitySpinner.getSelectedItemPosition());
        e.putInt("resIdx", resSpinner.getSelectedItemPosition());
        e.putInt("fpsIdx", fpsSpinner.getSelectedItemPosition());
        e.putInt("hdrIdx", hdrSpinner.getSelectedItemPosition());
        e.putInt("rangeIdx", rangeSpinner.getSelectedItemPosition());
        e.putInt("bitrateIdx", bitrateSpinner.getSelectedItemPosition());
        e.putInt("rotIdx", rotateSpinner.getSelectedItemPosition());
        e.putInt("flipIdx", flipSpinner.getSelectedItemPosition());
        e.putInt("cropPct", cropSeek.getProgress());
        e.putInt("speedPct", speedSeek.getProgress());
        e.putBoolean("reverse", reverseSwitch.isChecked());
        e.putInt("blurMode", blurModeSpinner.getSelectedItemPosition());
        e.putInt("blurStrength", blurSeek.getProgress());
        e.putInt("angle", angleSeek.getProgress());
        e.putBoolean("sharpOn", sharpSwitch.isChecked());
        e.putInt("sharpVal", sharpSeek.getProgress());
        e.putInt("audioMode", audioModeSpinner.getSelectedItemPosition());
        e.putInt("preset", presetSpinner.getSelectedItemPosition());
        e.putInt("vol", volSeek.getProgress());
        e.putInt("den", denSeek.getProgress());
        e.putInt("bass", bassSeek.getProgress());
        e.putInt("treb", trebSeek.getProgress());
        e.putInt("comp", compSeek.getProgress());
        e.putInt("loud", loudSeek.getProgress());
        e.putInt("grayIdx", graySpinner.getSelectedItemPosition());
        e.putString("subText", subtitleEdit.getText().toString());
        e.putInt("subPos", subtitlePosSpinner.getSelectedItemPosition());
        e.putInt("wmPos", wmPosSpinner.getSelectedItemPosition());
        e.putInt("wmScale", wmScaleSeek.getProgress());
        e.putInt("wmOpacity", wmOpacitySeek.getProgress());
        e.apply();
    }

    @Override
    protected void onPause() {
        super.onPause();
        savePrefs();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        if (cleanExitSwitch != null && cleanExitSwitch.isChecked()) {
            try { clearTempFiles(); } catch (Exception ignored) { }
        }
    }

    // ---------- 界面构建工具 ----------

    private LinearLayout card() {
        LinearLayout c = new LinearLayout(this);
        c.setOrientation(LinearLayout.VERTICAL);
        c.setBackgroundResource(R.drawable.card_bg);
        int p = dp(16);
        c.setPadding(p, p, p, p);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(14);
        c.setLayoutParams(lp);
        return c;
    }

    private LinearLayout cardTitle(String text) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setPadding(0, 0, 0, dp(12));
        View bar = new View(this);
        LinearLayout.LayoutParams bp = new LinearLayout.LayoutParams(dp(4), dp(18));
        bp.rightMargin = dp(10);
        bar.setLayoutParams(bp);
        bar.setBackgroundColor(C_ACCENT);
        accentBars.add(bar);
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextColor(C_TEXT);
        t.setTextSize(16);
        t.setTypeface(t.getTypeface(), android.graphics.Typeface.BOLD);
        row.addView(bar);
        row.addView(t);
        return row;
    }

    private TextView label(String text) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextColor(C_SUB);
        t.setTextSize(13);
        t.setPadding(0, dp(10), 0, dp(4));
        return t;
    }

    private TextView valueText(String text) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextColor(C_ACCENT);
        t.setTextSize(13);
        t.setPadding(0, dp(2), 0, dp(6));
        return t;
    }

    private GradientDrawable buttonBg(boolean primary) {
        GradientDrawable g = new GradientDrawable();
        g.setShape(GradientDrawable.RECTANGLE);
        g.setCornerRadius(dp(14));
        if (primary) {
            g.setColor(C_ACCENT);
        } else {
            g.setColor(Color.parseColor("#1E2632"));
            g.setStroke(dp(1), Color.parseColor("#2E3947"));
        }
        return g;
    }

    private GradientDrawable thumbBg() {
        GradientDrawable g = new GradientDrawable();
        g.setShape(GradientDrawable.OVAL);
        g.setColor(C_ACCENT);
        g.setStroke(dp(3), Color.parseColor("#0B0E13"));
        return g;
    }

    private void refreshAccentButtons(View v) {
        if (v instanceof Button) {
            Button b = (Button) v;
            if ("p".equals(b.getTag())) b.setBackground(buttonBg(true));
        } else if (v instanceof ViewGroup) {
            ViewGroup g = (ViewGroup) v;
            for (int i = 0; i < g.getChildCount(); i++) refreshAccentButtons(g.getChildAt(i));
        }
    }

    private void refreshAccent() {
        for (View bar : accentBars) bar.setBackgroundColor(C_ACCENT);
        for (SeekBar s : accentSeeks) {
            s.setThumb(thumbBg());
            s.setProgressTintList(ColorStateList.valueOf(C_ACCENT));
        }
        if (statusLabel != null) statusLabel.setTextColor(C_ACCENT);
        if (root != null) refreshAccentButtons(root);
    }

    private Button makeButton(String text, boolean primary) {
        Button b = new Button(this);
        b.setText(text);
        b.setAllCaps(false);
        b.setTypeface(b.getTypeface(), android.graphics.Typeface.BOLD);
        b.setPadding(dp(16), dp(14), dp(16), dp(14));
        b.setBackground(buttonBg(primary));
        b.setTag(primary ? "p" : "s");
        b.setTextColor(primary ? Color.parseColor("#0B0E13") : C_TEXT);
        b.setElevation(primary ? dp(2) : 0);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        b.setLayoutParams(lp);
        return b;
    }

    private Spinner makeSpinner(String[] items) {
        ArrayAdapter<String> a = new ArrayAdapter<>(this, R.layout.spinner_item, items);
        a.setDropDownViewResource(R.layout.spinner_dropdown);
        Spinner s = new Spinner(this);
        s.setAdapter(a);
        s.setSelection(0);
        s.setBackgroundResource(R.drawable.spinner_bg);
        s.setPadding(dp(6), dp(6), dp(6), dp(6));
        return s;
    }

    private void styleSwitch(Switch sw) {
        sw.setTextColor(C_TEXT);
    }

    private SeekBar makeSeek(int max, int progress) {
        SeekBar s = new SeekBar(this);
        s.setMax(max);
        s.setProgress(progress);
        s.setThumb(thumbBg());
        s.setThumbOffset(dp(0));
        s.setProgressTintList(ColorStateList.valueOf(C_ACCENT));
        s.setPadding(dp(2), dp(8), dp(2), dp(8));
        accentSeeks.add(s);
        return s;
    }

    private void bindSeek(SeekBar seek, final TextView val, final String unit) {
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar sb, int progress, boolean fromUser) {
                val.setText(progress + unit);
            }
            @Override
            public void onStartTrackingTouch(SeekBar sb) { }
            @Override
            public void onStopTrackingTouch(SeekBar sb) { }
        });
    }

    // 50 为中性档的滑块（低音/高音）
    private void bindNeutral(SeekBar seek, final TextView val) {
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar sb, int progress, boolean fromUser) {
                val.setText(progress == 50 ? "中性" : progress + "%");
            }
            @Override
            public void onStartTrackingTouch(SeekBar sb) { }
            @Override
            public void onStopTrackingTouch(SeekBar sb) { }
        });
    }

    private void bindAngle(SeekBar seek, final TextView val) {
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar sb, int progress, boolean fromUser) {
                if (progress == 0) val.setText("0° 水平");
                else if (progress == 90) val.setText("90° 垂直");
                else val.setText(progress + "°");
            }
            @Override
            public void onStartTrackingTouch(SeekBar sb) { }
            @Override
            public void onStopTrackingTouch(SeekBar sb) { }
        });
    }

    private void bindVol(SeekBar seek, final TextView val) {
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar sb, int progress, boolean fromUser) {
                double db = (progress - 50) / 4.0;
                if (Math.abs(db) < 0.05) val.setText("中性 0dB");
                else val.setText((db >= 0 ? "+" : "") + String.format(Locale.US, "%.1f", db) + "dB");
            }
            @Override
            public void onStartTrackingTouch(SeekBar sb) { }
            @Override
            public void onStopTrackingTouch(SeekBar sb) { }
        });
    }

    private int dp(int v) {
        return (int) (v * getResources().getDisplayMetrics().density + 0.5f);
    }

    // ---------- 权限 ----------

    private boolean hasReadPermission() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            return checkSelfPermission(Manifest.permission.READ_MEDIA_VIDEO) == PackageManager.PERMISSION_GRANTED;
        }
        return checkSelfPermission(Manifest.permission.READ_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED;
    }

    private String[] neededPermissions() {
        List<String> list = new ArrayList<>();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            list.add(Manifest.permission.READ_MEDIA_VIDEO);
        } else {
            list.add(Manifest.permission.READ_EXTERNAL_STORAGE);
        }
        return list.toArray(new String[0]);
    }

    // ---------- 选片 ----------

    private void pickVideo() {
        Intent i = new Intent(Intent.ACTION_PICK);
        i.setType("video/*");
        startActivityForResult(i, REQ_PICK);
    }

    private void pickWatermark() {
        Intent i = new Intent(Intent.ACTION_PICK);
        i.setType("image/*");
        startActivityForResult(i, REQ_PICK_WM);
    }

    // 自定义输出帧率输入（1～360）
    private void askCustomFps() {
        final EditText et = new EditText(this);
        et.setInputType(android.text.InputType.TYPE_CLASS_NUMBER);
        et.setHint("例如 240（最低 1，最高 360）");
        et.setText(String.valueOf((int) Math.round(customFps)));
        new AlertDialog.Builder(this)
                .setTitle("自定义输出帧率")
                .setMessage("想要多少帧就填多少帧（1～360）。填得越高，处理越慢。")
                .setView(et)
                .setPositiveButton("确定", new android.content.DialogInterface.OnClickListener() {
                    @Override
                    public void onClick(android.content.DialogInterface d, int w) {
                        double v;
                        try { v = Double.parseDouble(et.getText().toString().trim()); }
                        catch (Throwable t) { v = 60; }
                        if (v < 1) v = 60;
                        if (v > MAX_FPS) {
                            v = MAX_FPS;
                            statusLabel.setText("最高支持 " + MAX_FPS + " 帧，已按 " + MAX_FPS + " 帧处理");
                        } else {
                            statusLabel.setText("自定义帧率：" + fmt(v) + " 帧");
                        }
                        customFps = v;
                    }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQ_PICK && resultCode == RESULT_OK && data != null && data.getData() != null) {
            inputUri = data.getData();
            copyToCache();
        }
        if (requestCode == REQ_PICK_WM && resultCode == RESULT_OK && data != null && data.getData() != null) {
            try {
                String ts = new SimpleDateFormat("yyyyMMddHHmmss", Locale.US).format(new Date());
                File f = new File(getFilesDir(), "wm_" + ts + ".png");
                InputStream is = getContentResolver().openInputStream(data.getData());
                OutputStream os = new FileOutputStream(f);
                byte[] buf = new byte[64 * 1024];
                int n;
                while ((n = is.read(buf)) > 0) os.write(buf, 0, n);
                is.close();
                os.close();
                wmFile = f;
                wmNameLabel.setText("已选水印图（" + String.format(Locale.US, "%.0f KB", f.length() / 1024.0) + "）");
            } catch (Throwable t) {
                wmFile = null;
                wmNameLabel.setText("水印图读取失败");
                statusLabel.setText("水印图读取失败：" + t.getMessage());
            }
        }
    }

    private void copyToCache() {
        try {
            String ts = new SimpleDateFormat("yyyyMMddHHmmss", Locale.US).format(new Date());
            inputFile = new File(getFilesDir(), "in_" + ts + ".mp4");
            ContentResolver cr = getContentResolver();
            InputStream is = cr.openInputStream(inputUri);
            OutputStream os = new FileOutputStream(inputFile);
            byte[] buf = new byte[64 * 1024];
            int n;
            while ((n = is.read(buf)) > 0) os.write(buf, 0, n);
            is.close();
            os.close();

            sizeBytes = inputFile.length();
            probeVideo();

            String sizeText = sizeBytes >= 1024 * 1024
                    ? String.format(Locale.US, "%.2f MB", sizeBytes / 1024.0 / 1024.0)
                    : String.format(Locale.US, "%.0f KB", sizeBytes / 1024.0);
            String fpsText = String.format(Locale.US, "%.0f fps", srcFps);
            String dur = totalDurationSec > 1
                    ? String.format(Locale.US, " · %.1f 秒", totalDurationSec) : "";
            infoLabel.setText("已选：" + inputFile.getName() + "\n"
                    + srcW + "×" + srcH + " · " + fpsText + dur + " · " + codecText
                    + " · " + (hasAudio ? "含音频" : "无音频") + " · " + sizeText);
            Bitmap bmp = frameAt(0);
            if (bmp != null) {
                thumbView.setVisibility(View.VISIBLE);
                thumbView.setImageBitmap(bmp);
            }
            runBtn.setEnabled(true);
        } catch (Throwable t) {
            infoLabel.setText("读取失败：" + t.getMessage());
        }
    }

    private void probeVideo() {
        MediaMetadataRetriever retriever = new MediaMetadataRetriever();
        try {
            retriever.setDataSource(this, inputUri);
            String w = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH);
            String h = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT);
            String dur = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION);
            String fr = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_CAPTURE_FRAMERATE);
            String mime = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_MIMETYPE);
            String audio = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_HAS_AUDIO);
            if (w != null) srcW = Integer.parseInt(w);
            if (h != null) srcH = Integer.parseInt(h);
            if (dur != null) totalDurationSec = Long.parseLong(dur) / 1000.0;
            if (fr != null && fr.length() > 0) {
                try { srcFps = Double.parseDouble(fr); } catch (Throwable ignore) { srcFps = 30.0; }
            }
            if (srcFps < 1 || srcFps > 240) srcFps = 30.0;
            hasAudio = "1".equals(audio) || "true".equalsIgnoreCase(audio) || "yes".equalsIgnoreCase(audio);
            codecText = codecName(mime);
        } catch (Throwable ignore) {
        } finally {
            try { retriever.release(); } catch (Throwable ignore) { }
        }
    }

    // 在指定秒数抽一帧（MediaMetadataRetriever，不走 ffmpeg）
    private Bitmap frameAt(double secSec) {
        if (inputUri == null) return null;
        MediaMetadataRetriever r = new MediaMetadataRetriever();
        try {
            r.setDataSource(this, inputUri);
            long us = (long) (Math.max(0, secSec) * 1_000_000);
            return r.getFrameAtTime(us, MediaMetadataRetriever.OPTION_CLOSEST_SYNC);
        } catch (Throwable t) {
            return null;
        } finally {
            try { r.release(); } catch (Throwable ignore) { }
        }
    }

    private String codecName(String mime) {
        if (mime == null) return "视频";
        if (mime.contains("avc") || mime.contains("h264")) return "H.264";
        if (mime.contains("hevc") || mime.contains("h265")) return "HEVC";
        if (mime.contains("mp4v")) return "MPEG-4";
        if (mime.contains("vp9")) return "VP9";
        if (mime.contains("vp8")) return "VP8";
        return mime;
    }

    // ---------- 处理 ----------

    private void runProcess() {
        if (working || inputFile == null) return;
        working = true;
        runBtn.setEnabled(false);
        progressBar.setProgress(0);
        logBuf.setLength(0);
        statusLabel.setText("处理中…");

        // 收集参数
        int resIdx = resSpinner.getSelectedItemPosition();
        int formatIdx = formatSpinner.getSelectedItemPosition();
        int fpsIdx = fpsSpinner.getSelectedItemPosition();
        int fpsQIdx = fpsQualitySpinner.getSelectedItemPosition();
        int hdrIdx = hdrSpinner.getSelectedItemPosition();
        int rangeIdx = rangeSpinner.getSelectedItemPosition();
        int bitrateIdx = bitrateSpinner.getSelectedItemPosition();
        int codecIdx = codecSpinner.getSelectedItemPosition();
        int qualityIdx = qualitySpinner.getSelectedItemPosition();
        int rotIdx = rotateSpinner.getSelectedItemPosition();
        int flipIdx = flipSpinner.getSelectedItemPosition();
        int cropPct = cropSeek.getProgress();
        int speedPct = speedSeek.getProgress();
        boolean reverse = reverseSwitch.isChecked();
        int blurMode = blurModeSpinner.getSelectedItemPosition();
        int blurStrength = blurSeek.getProgress();
        int angle = angleSeek.getProgress();
        boolean sharpOn = sharpSwitch.isChecked();
        int sharpVal = sharpSeek.getProgress();
        int audioMode = audioModeSpinner.getSelectedItemPosition();
        int presetId = presetSpinner.getSelectedItemPosition();
        int volPct = volSeek.getProgress();
        int denPct = denSeek.getProgress();
        int bassPct = bassSeek.getProgress();
        int trebPct = trebSeek.getProgress();
        int compPct = compSeek.getProgress();
        int loudPct = loudSeek.getProgress();
        int grayIdx = graySpinner.getSelectedItemPosition();
        int subPos = subtitlePosSpinner.getSelectedItemPosition();
        String subText = subtitleEdit.getText().toString().trim();
        boolean hasWm = wmFile != null && wmFile.exists();
        int wmPos = wmPosSpinner.getSelectedItemPosition();
        int wmScalePct = Math.max(10, Math.min(60, wmScaleSeek.getProgress()));
        int wmOpacityPct = Math.max(5, Math.min(100, wmOpacitySeek.getProgress()));

        // 杜比 5.1 只能装进 MP4 / MKV / MOV，装不下就明确报错，不做静默降级
        if (audioMode == 6 && !(formatIdx == 0 || formatIdx == 1 || formatIdx == 2)) {
            working = false;
            runBtn.setEnabled(true);
            String msg = "杜比 5.1 音轨只能装进 MP4 / MKV / MOV，当前输出格式装不下，换一个再处理。";
            statusLabel.setText(msg);
            new AlertDialog.Builder(this).setTitle("格式装不下").setMessage(msg)
                    .setPositiveButton("知道了", null).show();
            return;
        }
        // 水印要叠画面，GIF / MP3 拼不了，明确提示不偷偷忽略
        if (hasWm && (formatIdx == 4 || formatIdx == 5)) {
            working = false;
            runBtn.setEnabled(true);
            statusLabel.setText("当前输出格式（GIF / MP3）加不了水印：换一个视频格式，或者点「去掉水印」再处理。");
            new AlertDialog.Builder(this).setTitle("水印加不上")
                    .setMessage("当前输出格式（GIF / MP3）加不了水印。换一个视频格式，或者点「去掉水印」再处理。")
                    .setPositiveButton("知道了", null).show();
            return;
        }
        boolean hasSub = subText.length() > 0;
        String subFontPath = null;
        if (hasSub) {
            if (formatIdx == 5) {
                working = false;
                runBtn.setEnabled(true);
                statusLabel.setText("MP3 只有声音，字幕加不进去：清空字幕文字或换个视频格式再处理。");
                new AlertDialog.Builder(this).setTitle("字幕加不上")
                        .setMessage("MP3 只有声音，字幕加不进去。清空字幕文字，或者换一个视频格式再处理。")
                        .setPositiveButton("知道了", null).show();
                return;
            }
            subFontPath = pickFontFile();
            if (subFontPath == null) {
                working = false;
                runBtn.setEnabled(true);
                statusLabel.setText("手机里没找到中文字体，字幕加不上：先清空字幕文字再处理。");
                new AlertDialog.Builder(this).setTitle("找不到字体")
                        .setMessage("手机里没找到可用的中文字体，字幕加不上去。可以先清空字幕文字再处理。")
                        .setPositiveButton("知道了", null).show();
                return;
            }
        }

        double speed = Math.max(0.5, Math.min(2.0, speedPct / 100.0));

        List<String> vf = new ArrayList<>();
        List<String> af = new ArrayList<>();

        // 1. 像素格式
        vf.add("format=yuv420p");

        // 2. 翻转
        if (flipIdx == 1) vf.add("hflip");
        else if (flipIdx == 2) vf.add("vflip");
        else if (flipIdx == 3) vf.add("hflip,vflip");

        // 3. 旋转（桌面 rotate 表达式）
        if (rotIdx == 1) vf.add("rotate=PI/2");
        else if (rotIdx == 2) vf.add("rotate=PI");
        else if (rotIdx == 3) vf.add("rotate=-PI/2");

        // 4. 中心裁剪
        double f = cropPct / 100.0;
        if (f < 0.99) {
            f = Math.max(0.60, Math.min(0.98, f));
            vf.add("crop=iw*" + fmt(f) + ":ih*" + fmt(f));
        }

        // 5. 变速
        if (Math.abs(speed - 1.0) > 0.01) {
            vf.add("setpts=PTS/" + fmt(speed));
            af.add("atempo=" + fmt(speed));
        }

        // 6. 倒放
        if (reverse) {
            vf.add("reverse");
            af.add("areverse");
        }

        // 7. 黑白影调（对齐桌面 AddGrayChain：YUV 原生滤镜，不用 curves/lut）
        boolean grayOn = grayIdx > 0;
        if (grayOn) {
            vf.add("hue=s=0");
            if (grayIdx == 2) {
                vf.add("eq=contrast=0.92:brightness=0.012:gamma=1.02");
                vf.add("gradfun=strength=0.8:radius=12");
            } else if (grayIdx == 3) {
                vf.add("eq=contrast=1.45:gamma=0.88");
                vf.add("gradfun=strength=1.1:radius=16");
            } else if (grayIdx == 4) {
                vf.add("eq=contrast=1.62:gamma=0.82:brightness=-0.02");
                vf.add("gradfun=strength=1.2:radius=20");
            } else if (grayIdx == 5) {
                vf.add("eq=contrast=1.20:gamma=0.95");
                vf.add("noise=alls=12:allf=t+u");
                vf.add("vignette=angle=PI/5:mode=forward");
            } else if (grayIdx == 6) {
                vf.add("eq=contrast=1.10");
                vf.add("colorbalance=rs=0.16:rm=0.12:rh=0.07:bs=-0.14:bm=-0.10:bh=-0.06");
            } else {
                vf.add("eq=contrast=1.18:gamma=0.95");
            }
        }

        // 7.5 HDR 观感：eq 调对比/亮度/饱和度；HDR10 用 zscale 转 BT.2020 PQ 10bit
        // 黑白模式下饱和度已无意义，省掉饱和度那一段（同桌面）
        if (hdrIdx == 1) {
            vf.add(grayOn ? "eq=contrast=1.10:gamma=0.95" : "eq=saturation=1.28:contrast=1.10:gamma=0.95");
        } else if (hdrIdx == 2) {
            vf.add(grayOn ? "eq=contrast=1.20:gamma=0.90:brightness=0.02" : "eq=saturation=1.48:contrast=1.20:gamma=0.90:brightness=0.02");
        } else if (hdrIdx == 3) {
            vf.add("zscale=primariesin=bt709:transferin=bt709:matrixin=bt709:rangein=limited"
                    + ":p=bt2020:t=smpte2084:m=bt2020nc:r=limited:npl=100");
            vf.add("format=yuv420p10le");
            codecIdx = 1; // HDR10 强制 HEVC 10bit
        }

        // 8. 方向模糊（源分辨率）
        if (blurMode == 2 && blurStrength > 0) {
            double s = Math.max(0.0, Math.min(1.0, blurStrength / 100.0));
            double radius = Math.max(1.0, s * 60.0 * Math.max(1, srcW) / 1920.0);
            vf.add("dblur=angle=" + angle + ":radius=" + fmt(radius) + ":planes=7");
        }

        // 9. 锐化 CAS
        if (sharpOn) {
            double cas = Math.max(0.0, Math.min(0.95, sharpVal / 100.0 * 0.9));
            if (cas >= 0.02) vf.add("cas=strength=" + fmt2(cas) + ":planes=1");
        }

        // 10. 时间模糊（快门拖影，源帧率上做）
        if (blurMode == 1 && blurStrength > 0) {
            double blurS = Math.max(0.0, Math.min(1.0, blurStrength / 100.0));
            double exposure = Math.min(0.30, 0.04 + blurS * 0.30);
            int frames = (int) Math.round(srcFps * exposure) + 1;
            frames = Math.max(2, Math.min(20, frames));
            vf.add("tmix=frames=" + frames + ":planes=7");
        }

        // 11. 帧率转换：极速档重复帧；标准/高精度用 minterpolate 运动补偿
        double targetFps = 0;
        if (fpsIdx >= 1 && fpsIdx < FPS_VALUES.length) {
            double fv = FPS_VALUES[fpsIdx];
            if (fv > 0) targetFps = fv;
            else if (fv < 0) targetFps = Math.max(1, Math.min(MAX_FPS, customFps));
        }
        if (targetFps > 0 && (targetFps > srcFps + 0.05 || targetFps < srcFps - 0.05)) {
            String tf = fmt(targetFps);
            if (fpsQIdx == 1) {
                vf.add("minterpolate=fps=" + tf + ":mi_mode=mci:mc_mode=obmc:me_mode=bilat:me=epzs:mb_size=16:search_param=24:vsbmc=0:scd=fdiff");
            } else if (fpsQIdx == 0) {
                vf.add("minterpolate=fps=" + tf + ":mi_mode=mci:mc_mode=obmc:me_mode=0:me=epzs:mb_size=16:search_param=8:vsbmc=0:scd=fdiff");
            } else {
                vf.add("fps=" + tf);
            }
        }

        // 12. 放大到目标画布
        int canvasW = 0, canvasH = 0;
        if (resIdx == 1) { canvasW = 1920; canvasH = 1080; }
        else if (resIdx == 2) { canvasW = 2560; canvasH = 1440; }
        else if (resIdx == 3) { canvasW = 3840; canvasH = 2160; }
        else if (resIdx == 4) { canvasW = 7680; canvasH = 4320; }
        if (canvasW > 0) {
            int[] fit = fitSize(srcW, srcH, canvasW, canvasH);
            int fw = fit[0];
            int fh = fit[1];
            vf.add("scale=" + fw + ":" + fh + ":flags=lanczos");
            if (fw != canvasW || fh != canvasH) {
                vf.add("pad=" + canvasW + ":" + canvasH + ":(ow-iw)/2:(oh-ih)/2:black");
            }
            vf.add("setsar=1");
        }
        int outW = canvasW > 0 ? canvasW : Math.max(1, srcW);
        int outH = canvasH > 0 ? canvasH : Math.max(1, srcH);
        int edgeMargin = Math.max(24, outH / 45);

        // 13. 字幕（drawtext，挂在成品画布上，字号随成品分辨率）
        if (hasSub) {
            try {
                File sf = new File(getFilesDir(), "subtitle.txt");
                FileOutputStream fos = new FileOutputStream(sf);
                fos.write(subText.getBytes("UTF-8"));
                fos.close();
                int subSize = Math.max(24, Math.round(outH * 0.03f));
                String px, py;
                if (subPos == 0) { px = String.valueOf(edgeMargin); py = String.valueOf(edgeMargin); }
                else if (subPos == 1) { px = "w-text_w-" + edgeMargin; py = String.valueOf(edgeMargin); }
                else if (subPos == 2) { px = "(w-text_w)/2"; py = "(h-text_h)/2"; }
                else if (subPos == 3) { px = String.valueOf(edgeMargin); py = "h-text_h-" + edgeMargin; }
                else { px = "w-text_w-" + edgeMargin; py = "h-text_h-" + edgeMargin; }
                vf.add("drawtext=expansion=none:fontfile=" + subFontPath
                        + ":textfile=" + sf.getAbsolutePath()
                        + ":fontsize=" + subSize
                        + ":fontcolor=white:borderw=2:bordercolor=black@0.85"
                        + ":x=" + px + ":y=" + py);
            } catch (Throwable t) {
                // 字幕写文件失败时不清掉整条链，但要让用户看见失败原因
                statusLabel.setText("字幕没加上：" + t.getMessage());
            }
        }

        // 音频基础滤镜
        String baseAf = buildAudioBase(audioMode, presetId, denPct, bassPct, trebPct, compPct, loudPct);
        if (baseAf.length() > 0) {
            String[] parts = baseAf.split(",");
            for (String p : parts) {
                if (p.length() > 0) af.add(p);
            }
        }
        // 音量
        double volDb = (volPct - 50) / 4.0;
        if (Math.abs(volDb) > 0.05) af.add("volume=" + fmt(volDb) + "dB");

        // 码率：手动指定优先，否则按规格估算
        int longSide = Math.max(srcW, srcH);
        if (resIdx == 1) longSide = 1920;
        else if (resIdx == 2) longSide = 2560;
        else if (resIdx == 3) longSide = 3840;
        else if (resIdx == 4) longSide = 7680;
        double fpsForBit = targetFps > 0 ? targetFps : srcFps;
        int baseKbps = longSide >= 3000 ? 45000 : (longSide >= 2400 ? 22000 : (longSide >= 1800 ? 12000 : 7000));
        double fpsFactor = fpsForBit <= 35 ? 1.0 : Math.min(1.6, 1.0 + 0.25 * (Math.log(fpsForBit / 30.0) / Math.log(2.0)));
        int kbps = (int) Math.round(baseKbps * fpsFactor / 1000.0) * 1000;
        kbps = Math.max(3000, Math.min(250000, kbps));
        int manualKbps = BITRATE_VALUES[bitrateIdx];
        if (manualKbps > 0) kbps = manualKbps;

        int limitSec = RANGE_SECONDS[rangeIdx];
        boolean customRange = limitSec == -1;
        double segStart = 0, segEnd = 0;
        if (customRange) {
            segStart = Math.max(0, customStart);
            segEnd = customEnd > segStart ? customEnd : totalDurationSec;
        }

        // 12GB 成片体积保护：按实际输出时长反推允许的最高码率，防止长片顶破 B站 12GB 上限
        double clipDur;
        if (customRange) clipDur = Math.max(0, segEnd - segStart);
        else if (limitSec > 0) clipDur = limitSec;
        else clipDur = totalDurationSec;
        double effSec = clipDur / Math.max(0.1, Math.min(2.0, Math.max(0.5, speed)));
        double maxBySizeKbps = effSec > 1 ? 11.5 * 8.0 * 1024.0 / effSec * 1000.0 : 250000;
        kbps = Math.max(1000, Math.min(250000, (int) Math.min(maxBySizeKbps, kbps)));

        outFormatIdx = formatIdx;
        boolean isGif = formatIdx == 4;
        boolean isMp3 = formatIdx == 5;
        boolean isAvi = formatIdx == 6;
        boolean isWebm = formatIdx == 3;
        String ext = FORMAT_EXT[Math.min(formatIdx, FORMAT_EXT.length - 1)];

        String ts = new SimpleDateFormat("yyyyMMddHHmmss", Locale.US).format(new Date());
        outputFile = new File(getFilesDir(), "out_" + ts + "." + ext);

        List<String> cmd = new ArrayList<>();
        cmd.add("-y");
        if (customRange && segStart > 0) { cmd.add("-ss"); cmd.add(fmt(segStart)); }
        cmd.add("-i");
        cmd.add(inputFile.getAbsolutePath());
        if (hasWm) {
            cmd.add("-i");
            cmd.add(wmFile.getAbsolutePath());
        }
        if (customRange) {
            double dur = segEnd - segStart;
            if (dur > 0.01) { cmd.add("-t"); cmd.add(fmt(dur)); }
        } else if (limitSec > 0) { cmd.add("-t"); cmd.add(String.valueOf(limitSec)); }

        // GIF：滤镜链末尾追加调色板生成/使用
        if (isGif) {
            String g = vf.isEmpty() ? "" : join(vf, ",") + ",";
            g += "fps=12,scale=480:-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=3";
            vf.clear();
            vf.add(g);
        }

        if (isMp3) {
            cmd.add("-vn");
        } else if (hasWm) {
            // 水印：主画面滤镜链 + 第二路水印图缩放/调透明度后 overlay（对齐桌面 filter_complex 写法）
            String chain = vf.isEmpty() ? "null" : join(vf, ",");
            int wmW = Math.max(8, (int) Math.round(outW * (wmScalePct / 100.0)));
            String op = fmt2(wmOpacityPct / 100.0);
            String wmOx, wmOy;
            if (wmPos == 0) { wmOx = String.valueOf(edgeMargin); wmOy = String.valueOf(edgeMargin); }
            else if (wmPos == 1) { wmOx = "main_w-overlay_w-" + edgeMargin; wmOy = String.valueOf(edgeMargin); }
            else if (wmPos == 2) { wmOx = "(main_w-overlay_w)/2"; wmOy = "(main_h-overlay_h)/2"; }
            else if (wmPos == 3) { wmOx = String.valueOf(edgeMargin); wmOy = "main_h-overlay_h-" + edgeMargin; }
            else { wmOx = "main_w-overlay_w-" + edgeMargin; wmOy = "main_h-overlay_h-" + edgeMargin; }
            String fc = "[0:v]" + chain + "[main];[1:v]scale=" + wmW + ":-1,format=rgba,colorchannelmixer=aa=" + op
                    + "[wm];[main][wm]overlay=" + wmOx + ":" + wmOy + "[out]";
            cmd.add("-filter_complex"); cmd.add(fc);
            cmd.add("-map"); cmd.add("[out]");
            cmd.add("-map"); cmd.add("0:a:0?");
        } else {
            cmd.add("-map"); cmd.add("0:v:0");
            if (!isGif) { cmd.add("-map"); cmd.add("0:a:0?"); }
        }
        if (!isMp3 && !hasWm && !vf.isEmpty()) { cmd.add("-vf"); cmd.add(join(vf, ",")); }
        boolean hasAf = !af.isEmpty();
        if (hasAf && !isGif) { cmd.add("-af"); cmd.add(join(af, ",")); }

        boolean hevc = codecIdx == 1;
        boolean hdr10 = hdrIdx == 3;
        String preset = qualityIdx == 1 ? "ultrafast" : (qualityIdx == 2 ? "fast" : "superfast");
        int maxKbps = kbps;
        int minKbps = kbps;
        int bufKbps = kbps;

        if (isGif) {
            cmd.add("-c:v"); cmd.add("gif");
        } else if (isAvi) {
            // AVI：mpeg4 part 2 + 8-bit，不走 x264/x265 的 profile/tag/x265 参数
            cmd.add("-c:v"); cmd.add("mpeg4");
            cmd.add("-b:v"); cmd.add(kbps + "k");
            cmd.add("-maxrate"); cmd.add(maxKbps + "k");
            cmd.add("-minrate"); cmd.add(minKbps + "k");
            cmd.add("-bufsize"); cmd.add(bufKbps + "k");
            cmd.add("-pix_fmt"); cmd.add("yuv420p");
        } else if (isWebm) {
            // WebM：VP9，row-mt 多核并行
            cmd.add("-c:v"); cmd.add("libvpx-vp9");
            cmd.add("-b:v"); cmd.add(kbps + "k");
            cmd.add("-pix_fmt"); cmd.add("yuv420p");
            cmd.add("-row-mt"); cmd.add("1");
        } else {
            cmd.add("-c:v"); cmd.add(hevc ? "libx265" : "libx264");
            cmd.add("-preset"); cmd.add(preset);
            cmd.add("-b:v"); cmd.add(kbps + "k");
            cmd.add("-maxrate"); cmd.add(maxKbps + "k");
            cmd.add("-minrate"); cmd.add(minKbps + "k");
            cmd.add("-bufsize"); cmd.add(bufKbps + "k");
            if (hevc) {
                cmd.add("-tag:v"); cmd.add("hvc1");
                cmd.add("-x265-params"); cmd.add("log-level=error:vbv-cbr=1:vbv-maxrate=" + kbps + ":vbv-bufsize=" + kbps);
            } else {
                cmd.add("-x264-params"); cmd.add("nal_hrd=cbr");
            }
            if (hdr10) {
                cmd.add("-pix_fmt"); cmd.add("yuv420p10le");
                cmd.add("-profile:v"); cmd.add("main10");
            } else {
                cmd.add("-pix_fmt"); cmd.add("yuv420p");
                if (!hevc) { cmd.add("-profile:v"); cmd.add("high"); }
            }
        }

        if (isGif) {
            // GIF 无音频
        } else if (isMp3) {
            cmd.add("-c:a"); cmd.add("libmp3lame"); cmd.add("-q:a"); cmd.add("0");
        } else if (isAvi) {
            cmd.add("-c:a"); cmd.add("libmp3lame"); cmd.add("-b:a"); cmd.add("320k");
        } else if (isWebm) {
            cmd.add("-c:a"); cmd.add("libopus"); cmd.add("-b:a"); cmd.add("320k");
        } else if (hasAf) {
            if (audioMode == 2) {
                cmd.add("-c:a"); cmd.add("flac"); cmd.add("-sample_fmt"); cmd.add("s32"); cmd.add("-compression_level"); cmd.add("3"); cmd.add("-ar"); cmd.add("96000"); cmd.add("-ac"); cmd.add("2");
            } else if (audioMode == 3) {
                cmd.add("-c:a"); cmd.add("flac"); cmd.add("-sample_fmt"); cmd.add("s32"); cmd.add("-compression_level"); cmd.add("3"); cmd.add("-ar"); cmd.add("192000"); cmd.add("-ac"); cmd.add("2");
            } else if (audioMode == 6) {
                // 杜比 5.1：E-AC-3 / 48kHz / 6 声道 / 640kbps（对上 B站杜比音效投稿要求）
                cmd.add("-c:a"); cmd.add("eac3"); cmd.add("-b:a"); cmd.add("640k"); cmd.add("-ar"); cmd.add("48000"); cmd.add("-ac"); cmd.add("6");
            } else if (audioMode == 0) {
                cmd.add("-c:a"); cmd.add("aac"); cmd.add("-b:a"); cmd.add("320k");
                cmd.add("-ar"); cmd.add("48000"); cmd.add("-ac"); cmd.add("2");
            } else {
                cmd.add("-c:a"); cmd.add("aac"); cmd.add("-b:a"); cmd.add("320k");
                cmd.add("-ar"); cmd.add("48000"); cmd.add("-ac"); cmd.add("2");
            }
        } else {
            cmd.add("-c:a"); cmd.add("copy");
        }

        if (formatIdx == 0 || formatIdx == 2) cmd.add("-movflags"); cmd.add("+faststart");
        int t = THREAD_CHOICES[Math.min(threadIdx, THREAD_CHOICES.length - 1)];
        if (t > 0) { cmd.add("-threads"); cmd.add(String.valueOf(t)); }
        cmd.add(outputFile.getAbsolutePath());

        final String[] cmdArr = cmd.toArray(new String[0]);
        FFmpegKit.executeWithArgumentsAsync(cmdArr, new FFmpegSessionCompleteCallback() {
            @Override
            public void apply(FFmpegSession session) {
                final ReturnCode rc = session.getReturnCode();
                main.post(new Runnable() {
                    @Override
                    public void run() {
                        working = false;
                        runBtn.setEnabled(true);
                        if (rc != null && rc.isValueSuccess()) {
                            progressBar.setProgress(100);
                            importToGallery();
                            if (beepSwitch != null && beepSwitch.isChecked()) playDoneBeep();
                        } else {
                            progressBar.setProgress(0);
                            String out;
                            synchronized (logBuf) { out = logBuf.toString(); }
                            writeErrorLog(out);
                            String tail = out.length() > 500 ? out.substring(out.length() - 500) : out;
                            statusLabel.setText("处理失败：" + (tail.trim().isEmpty() ? "编码错误" : tail.trim()));
                        }
                    }
                });
            }
        }, new LogCallback() {
            @Override
            public void apply(com.arthenica.ffmpegkit.Log log) {
                if (log != null && log.getMessage() != null) {
                    synchronized (logBuf) {
                        logBuf.append(log.getMessage()).append('\n');
                    }
                }
            }
        }, new StatisticsCallback() {
            @Override
            public void apply(Statistics st) {
                main.post(new Runnable() {
                    @Override
                    public void run() {
                        float fps = st.getVideoFps();
                        double procSec = fps > 0.01 ? st.getVideoFrameNumber() / fps : st.getTime() / 1000.0;
                        double spd = st.getSpeed();
                        int pct = 0;
                        if (totalDurationSec > 1) {
                            pct = (int) Math.min(100, Math.max(0, procSec / totalDurationSec * 100));
                        }
                        progressBar.setProgress(pct);
                        String text = "处理中… " + pct + "%  已处理 " + fmtSec(procSec);
                        if (totalDurationSec > 1) {
                            double remain = Math.max(0, totalDurationSec - procSec);
                            if (spd > 0.05) remain = remain / spd;
                            text += " / 共 " + fmtSec(totalDurationSec) + "，预计剩余 " + fmtSec(remain);
                        }
                        statusLabel.setText(text);
                    }
                });
            }
        });
    }

    // 音频基础滤镜（对齐桌面 Ffmpeg.cs）
    private String buildAudioBase(int mode, int presetId, int den, int bass, int treb, int comp, int loud) {
        List<String> p = new ArrayList<>();
        if (mode == 1) {
            // AAC 超分增强
            p.add("aresample=48000,highpass=f=20,bass=g=2.5:f=100");
            p.add("equalizer=f=3000:t=q:w=1.4:g=1.6,equalizer=f=10000:t=q:w=2:g=2.2");
            p.add("treble=g=3.5:f=10000,aexciter=amount=1.5:drive=3:freq=8000:blend=1");
            p.add("acompressor=threshold=0.08:ratio=2:attack=8:release=150:makeup=1.1");
            p.add("stereowiden=delay=20:feedback=0.3:crossfeed=0.3:drymix=0.85,alimiter=limit=0.95");
        } else if (mode == 2) {
            // 无损 ALAC 96k：基础去噪 + 轻量美化，不做重度压缩
            p.add("aresample=96000,highpass=f=20,bass=g=2:f=100");
            p.add("equalizer=f=3000:t=q:w=1.4:g=1.2,aexciter=amount=1.2:drive=2.5:freq=8000:blend=1");
            p.add("alimiter=limit=0.95");
        } else if (mode == 3) {
            // 母带级无损 192k：轻降噪 + 宽频 EQ + 激励 + 轻压缩保动态 + 响度标准化
            p.add("aresample=192000,afftdn=nr=8,highpass=f=25");
            p.add("equalizer=f=80:t=q:w=1.2:g=1.2,equalizer=f=3000:t=q:w=1.4:g=1.0,equalizer=f=10000:t=q:w=2:g=1.6");
            p.add("aexciter=amount=1.2:drive=2.5:freq=8500:blend=1");
            p.add("acompressor=threshold=0.15:ratio=1.5:attack=12:release=200:makeup=1.0");
            p.add("alimiter=limit=0.95,loudnorm=I=-16:TP=-1.5:LRA=11");
        } else if (mode == 4) {
            // 母带精修：降噪 + EQ + 压缩 + 限幅 + 响度
            p.add("aresample=48000,afftdn=nr=10,highpass=f=30");
            p.add("bass=g=2:f=100,treble=g=2.5:f=10000,equalizer=f=3000:t=q:w=1.4:g=1.2,aexciter=amount=1.5:drive=3:freq=8500:blend=1");
            p.add("acompressor=threshold=0.1:ratio=3:attack=10:release=180:makeup=1.2");
            p.add("alimiter=limit=0.95,loudnorm=I=-16:TP=-1.5:LRA=11");
        } else if (mode == 5) {
            return manualFilter(den, bass, treb, comp, loud);
        } else if (mode == 6) {
            // 杜比 5.1：先把任意源规整成立体声（需要时先挂音效预设），再上混成 5.1
            // （中置/环绕取镜像，低频取和的一半），这样 eac3 编码器才认，B站投稿页才会出现「杜比音效」开关
            String preset = presetId > 0 ? presetFilter(presetId) : "";
            if (preset.length() > 0) p.add("aformat=channel_layouts=stereo," + preset);
            p.add("aformat=channel_layouts=stereo,pan=5.1|FL=c0|FR=c1|FC=0.707*c0+0.707*c1|LFE=0.5*c0+0.5*c1|BL=0.707*c0|BR=0.707*c1");
            return join(p, ",");
        }
        String preset = presetId > 0 ? presetFilter(presetId) : "";
        if (preset.length() > 0) p.add(preset);
        return join(p, ",");
    }

    // 手动精修（照搬桌面 BuildManualFilter）
    private String manualFilter(int den, int bass, int treb, int comp, int loud) {
        List<String> p = new ArrayList<>();
        p.add("aresample=48000");
        if (den > 0) {
            int nr = Math.max(1, Math.min(30, den));
            p.add("afftdn=nr=" + nr);
        }
        double bg = (bass - 50) / 5.0;
        if (Math.abs(bg) > 0.05) p.add("bass=g=" + fmt(bg) + ":f=100");
        double tg = (treb - 50) / 5.0;
        if (Math.abs(tg) > 0.05) p.add("treble=g=" + fmt(tg) + ":f=10000");
        if (comp > 0) {
            double ratio = 1.0 + comp / 25.0;
            p.add("acompressor=threshold=0.12:ratio=" + fmt(ratio) + ":attack=10:release=180:makeup=1.1");
        }
        double lufs = -24 + loud / 100.0 * 10.0;
        p.add("loudnorm=I=" + fmt(lufs) + ":TP=-1.5:LRA=11");
        return join(p, ",");
    }

    private String presetFilter(int id) {
        switch (id) {
            case 1: return "stereowiden=delay=20:feedback=0.3:crossfeed=0.3:drymix=0.8,haas,equalizer=f=3000:t=q:w=1.4:g=1.2";
            case 2: return "lowshelf=g=6:f=200,bass=g=4:f=90,equalizer=f=200:t=q:w=1.2:g=-2,treble=g=-2:f=10000";
            case 3: return "aecho=0.8:0.7:40:0.3,equalizer=f=1000:t=q:w=1.2:g=2,equalizer=f=3000:t=q:w=1.5:g=1";
            case 4: return "aecho=0.8:0.6:80:0.4,equalizer=f=2000:t=q:w=1.5:g=1.5,aexciter=amount=1.5:drive=3:freq=9000:blend=1";
            case 5: return "bandpass=f=1700:width_type=h:width=3000,equalizer=f=2000:t=q:w=1.2:g=1.5";
            case 6: return "equalizer=f=800:t=q:w=1.4:g=1,equalizer=f=3000:t=q:w=1.5:g=1.2";
            case 7: return "bass=g=2.5:f=120,equalizer=f=4000:t=q:w=1.4:g=2,aexciter=amount=1.5:drive=3:freq=8500:blend=1";
            case 8: return "lowshelf=g=3:f=150,equalizer=f=800:t=q:w=1.3:g=1.5,treble=g=-1:f=12000";
            case 9: return "equalizer=f=300:t=q:w=1.4:g=-2,equalizer=f=3500:t=q:w=1.3:g=2.5,equalizer=f=6000:t=q:w=2:g=1.5,aexciter=amount=2:drive=3.5:freq=9500:blend=1";
            default: return "";
        }
    }

    // 自定义片段起止时间输入
    private void askCustomRange() {
        if (inputUri == null) {
            statusLabel.setText("请先选择一个视频，再设置自定义片段。");
            return;
        }
        stopCustomPreview();
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        int p = dp(16);
        box.setPadding(p, p, p, p);

        customPreview = new ImageView(this);
        customPreview.setScaleType(ImageView.ScaleType.CENTER_CROP);
        customPreview.setBackgroundColor(Color.BLACK);
        LinearLayout.LayoutParams pvLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, dp(170));
        pvLp.bottomMargin = dp(10);
        customPreview.setLayoutParams(pvLp);
        box.addView(customPreview);

        final TextView infoLbl = new TextView(this);
        infoLbl.setTextColor(C_SUB);
        infoLbl.setTextSize(12);
        infoLbl.setPadding(0, dp(2), 0, dp(10));
        box.addView(infoLbl);

        final EditText startEt = new EditText(this);
        startEt.setInputType(android.text.InputType.TYPE_CLASS_NUMBER | android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL);
        startEt.setHint("开始秒，如 0");
        startEt.setText(customStart > 0 ? fmt(customStart) : "0");
        final EditText endEt = new EditText(this);
        endEt.setInputType(android.text.InputType.TYPE_CLASS_NUMBER | android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL);
        endEt.setHint("结束秒，如 15");
        endEt.setText(customEnd > 0 ? fmt(customEnd) : "");
        box.addView(startEt);
        box.addView(endEt);

        final Button previewBtn = makeButton("预览片段", false);
        LinearLayout.LayoutParams pbLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        pbLp.topMargin = dp(12);
        previewBtn.setLayoutParams(pbLp);
        box.addView(previewBtn);

        // 进入对话框先显示起点画面
        double initStart = Math.max(0, customStart);
        Bitmap first = frameAt(initStart);
        if (first != null) customPreview.setImageBitmap(first);
        infoLbl.setText("全片 " + fmtSec(totalDurationSec) + "，拖动下面时间看片段");

        previewBtn.setOnClickListener(v -> {
            double s = parseDouble(startEt.getText().toString());
            double e = parseDouble(endEt.getText().toString());
            if (e <= s) e = totalDurationSec;
            s = Math.max(0, s);
            if (e <= s) { infoLbl.setText("片段长度为 0，无法预览"); return; }
            previewBtn.setEnabled(false);
            runPreview(s, e, infoLbl, () -> previewBtn.setEnabled(true));
        });

        final AlertDialog dlg = new AlertDialog.Builder(this)
                .setTitle("自定义片段（秒）")
                .setView(box)
                .setPositiveButton("确定", (d, w) -> {
                    double s = parseDouble(startEt.getText().toString());
                    double e = parseDouble(endEt.getText().toString());
                    if (e <= s) e = totalDurationSec;
                    customStart = Math.max(0, s);
                    customEnd = e;
                    statusLabel.setText("片段：" + fmtSec(customStart) + " ~ " + fmtSec(customEnd));
                })
                .setNegativeButton("取消", null)
                .create();
        dlg.setOnDismissListener(d -> stopCustomPreview());
        dlg.show();
    }

    // 抽取片段内等距帧并轮播
    private void runPreview(double s, double e, TextView info, final java.lang.Runnable done) {
        stopCustomPreview();
        int n = 8;
        for (int i = 0; i < n; i++) {
            double t = s + (e - s) * (n == 1 ? 0 : (double) i / (n - 1));
            Bitmap b = frameAt(t);
            if (b != null) playFrames.add(b);
        }
        if (playFrames.isEmpty()) {
            info.setText("预览抽取失败");
            done.run();
            return;
        }
        previewing = true;
        playIndex = 0;
        info.setText("预览中：" + fmtSec(s) + " ~ " + fmtSec(e) + "（" + playFrames.size() + " 帧）");
        main.postDelayed(() -> {
            if (previewing) main.post(playStep);
        }, 120);
        main.postDelayed(done, 200);
    }

    private void stopCustomPreview() {
        previewing = false;
        main.removeCallbacks(playStep);
        playFrames.clear();
        playIndex = 0;
    }

    private double parseDouble(String t) {
        try { return Double.parseDouble(t.trim()); } catch (Throwable e) { return 0; }
    }

    private void playDoneBeep() {
        try {
            Uri uri = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION);
            Ringtone r = RingtoneManager.getRingtone(this, uri);
            if (r != null) r.play();
        } catch (Throwable ignored) { }
    }

    // 等比内接画布（照搬桌面 FitSize）
    private int[] fitSize(int sw, int sh, int maxW, int maxH) {
        if (sw < 2) sw = 2;
        if (sh < 2) sh = 2;
        double scale = Math.min((double) maxW / sw, (double) maxH / sh);
        int fw = Math.max(2, (int) Math.round(sw * scale)) & ~1;
        int fh = Math.max(2, (int) Math.round(sh * scale)) & ~1;
        if (fw > maxW) fw = maxW & ~1;
        if (fh > maxH) fh = maxH & ~1;
        return new int[]{fw, fh};
    }

    // ---------- 输出 / 辅助 ----------

    private void writeErrorLog(String text) {
        try {
            File f = new File(getFilesDir(), "last_error.txt");
            FileOutputStream os = new FileOutputStream(f);
            os.write(text.getBytes("UTF-8"));
            os.close();
        } catch (Throwable ignore) {
        }
    }

    private void importToGallery() {
        try {
            ContentResolver cr = getContentResolver();
            ContentValues values = new ContentValues();
            int fi = Math.min(outFormatIdx, FORMAT_EXT.length - 1);
            String ext = FORMAT_EXT[fi];
            String mime;
            String relDir;
            Uri uri;
            switch (fi) {
                case 4:
                    mime = "image/gif";
                    relDir = "Pictures/VideoStudioAndroid";
                    uri = MediaStore.Images.Media.EXTERNAL_CONTENT_URI;
                    break;
                case 5:
                    mime = "audio/mpeg";
                    relDir = "Audio/VideoStudioAndroid";
                    uri = MediaStore.Audio.Media.EXTERNAL_CONTENT_URI;
                    break;
                case 3:
                    mime = "video/webm";
                    relDir = "Movies/VideoStudioAndroid";
                    uri = MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
                    break;
                case 6:
                    mime = "video/avi";
                    relDir = "Movies/VideoStudioAndroid";
                    uri = MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
                    break;
                case 1:
                    mime = "video/x-matroska";
                    relDir = "Movies/VideoStudioAndroid";
                    uri = MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
                    break;
                case 2:
                    mime = "video/quicktime";
                    relDir = "Movies/VideoStudioAndroid";
                    uri = MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
                    break;
                default:
                    mime = "video/mp4";
                    relDir = "Movies/VideoStudioAndroid";
                    uri = MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
                    break;
            }
            String name = "vs_" + new SimpleDateFormat("yyyyMMddHHmmss", Locale.US).format(new Date()) + "." + ext;
            values.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
            values.put(MediaStore.MediaColumns.MIME_TYPE, mime);
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                values.put(MediaStore.MediaColumns.RELATIVE_PATH, relDir);
            }
            Uri dest = cr.insert(uri, values);
            OutputStream os = cr.openOutputStream(dest);
            copyFile(outputFile, os);
            os.close();
            statusLabel.setText("完成：已存到 " + relDir + "/" + name);
        } catch (Throwable t) {
            statusLabel.setText("保存失败：" + t.getMessage());
        }
    }

    private void copyFile(File in, OutputStream os) throws Exception {
        InputStream is = new java.io.FileInputStream(in);
        byte[] buf = new byte[64 * 1024];
        int n;
        while ((n = is.read(buf)) > 0) os.write(buf, 0, n);
        is.close();
    }

    // 找系统自带的中文字体文件给 drawtext 用（安卓没有雅黑，用内置思源/Noto）
    private String pickFontFile() {
        String[] cands = {
                "/system/fonts/NotoSansCJK-Regular.ttc",
                "/system/fonts/NotoSansCJKsc-Regular.otf",
                "/system/fonts/NotoSansSC-Regular.otf",
                "/system/fonts/NotoSansHans-Regular.otf",
                "/system/fonts/DroidSansFallbackFull.ttf",
                "/system/fonts/DroidSansFallback.ttf"
        };
        for (String c : cands) {
            if (new File(c).exists()) return c;
        }
        return null;
    }

    private String fmt(double v) {
        String s = String.format(Locale.US, "%.3f", v);
        if (s.contains(".")) {
            s = s.replaceAll("0+$", "").replaceAll("\\.$", "");
        }
        return s;
    }

    private String fmt2(double v) {
        return String.format(Locale.US, "%.2f", v);
    }

    private String fmtSec(double sec) {
        if (sec < 0) sec = 0;
        int m = (int) (sec / 60);
        int s = (int) (sec % 60);
        return String.format(Locale.US, "%d:%02d", m, s);
    }

    private String join(List<String> l, String sep) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < l.size(); i++) {
            if (i > 0) sb.append(sep);
            sb.append(l.get(i));
        }
        return sb.toString();
    }
}
