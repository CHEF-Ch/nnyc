package com.limelight.preferences;


import android.content.Context;
import android.content.SharedPreferences;
import android.opengl.EGL14;
import android.opengl.EGLConfig;
import android.opengl.EGLContext;
import android.opengl.EGLDisplay;
import android.opengl.EGLSurface;
import android.opengl.GLES20;
import android.os.Build;
import java.util.concurrent.atomic.AtomicBoolean;

public class GlPreferences {
    private static final String PREF_NAME = "GlPreferences";

    private static final String FINGERPRINT_PREF_STRING = "Fingerprint";
    private static final String GL_RENDERER_PREF_STRING = "Renderer";

    private SharedPreferences prefs;
    public String glRenderer;
    public String savedFingerprint;

    private GlPreferences(SharedPreferences prefs) {
        this.prefs = prefs;
    }

    public static GlPreferences readPreferences(Context context) {
        SharedPreferences prefs = context.getSharedPreferences(PREF_NAME, 0);
        GlPreferences glPrefs = new GlPreferences(prefs);

        glPrefs.glRenderer = prefs.getString(GL_RENDERER_PREF_STRING, "");
        glPrefs.savedFingerprint = prefs.getString(FINGERPRINT_PREF_STRING, "");

        return glPrefs;
    }

    private static final AtomicBoolean probing = new AtomicBoolean();

    public static void refreshRendererAsync(Context context) {
        GlPreferences cached = readPreferences(context);
        if ((Build.FINGERPRINT.equals(cached.savedFingerprint) && !cached.glRenderer.isEmpty())
                || !probing.compareAndSet(false, true)) return;
        new Thread(() -> {
            try {
                forDecoder(context);
            } finally {
                probing.set(false);
            }
        }, "nnyc GL renderer").start();
    }

    // A shortcut or an immediate first stream can reach the decoder before the background probe ends.
    public static synchronized GlPreferences forDecoder(Context context) {
        GlPreferences cached = readPreferences(context);
        if (Build.FINGERPRINT.equals(cached.savedFingerprint) && !cached.glRenderer.isEmpty()) return cached;
        cached.glRenderer = "";
        try {
            String renderer = readRenderer();
            if (renderer != null && !renderer.isEmpty()) {
                cached.glRenderer = renderer;
                cached.savedFingerprint = Build.FINGERPRINT;
                cached.writePreferences();
            }
        } catch (RuntimeException e) {
            android.util.Log.w("nnyc", "GL renderer probe unavailable", e);
        }
        return cached;
    }

    private static String readRenderer() {
        EGLDisplay display = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY);
        int[] version = new int[2];
        if (display == EGL14.EGL_NO_DISPLAY || !EGL14.eglInitialize(display, version, 0, version, 1)) return null;
        EGLContext context = EGL14.EGL_NO_CONTEXT;
        EGLSurface surface = EGL14.EGL_NO_SURFACE;
        try {
            EGLConfig[] configs = new EGLConfig[1];
            int[] count = new int[1];
            int[] attributes = { EGL14.EGL_SURFACE_TYPE, EGL14.EGL_PBUFFER_BIT,
                    EGL14.EGL_RENDERABLE_TYPE, EGL14.EGL_OPENGL_ES2_BIT, EGL14.EGL_NONE };
            if (!EGL14.eglChooseConfig(display, attributes, 0, configs, 0, 1, count, 0) || count[0] == 0) return null;
            context = EGL14.eglCreateContext(display, configs[0], EGL14.EGL_NO_CONTEXT,
                    new int[] { EGL14.EGL_CONTEXT_CLIENT_VERSION, 2, EGL14.EGL_NONE }, 0);
            if (context == EGL14.EGL_NO_CONTEXT) return null;
            surface = EGL14.eglCreatePbufferSurface(display, configs[0],
                    new int[] { EGL14.EGL_WIDTH, 1, EGL14.EGL_HEIGHT, 1, EGL14.EGL_NONE }, 0);
            if (surface == EGL14.EGL_NO_SURFACE || !EGL14.eglMakeCurrent(display, surface, surface, context)) return null;
            return GLES20.glGetString(GLES20.GL_RENDERER);
        } finally {
            EGL14.eglMakeCurrent(display, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT);
            if (surface != EGL14.EGL_NO_SURFACE) EGL14.eglDestroySurface(display, surface);
            if (context != EGL14.EGL_NO_CONTEXT) EGL14.eglDestroyContext(display, context);
            EGL14.eglTerminate(display);
            EGL14.eglReleaseThread();
        }
    }

    public boolean writePreferences() {
        return prefs.edit()
                .putString(GL_RENDERER_PREF_STRING, glRenderer)
                .putString(FINGERPRINT_PREF_STRING, savedFingerprint)
                .commit();
    }
}
