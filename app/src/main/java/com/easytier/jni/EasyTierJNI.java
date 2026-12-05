package com.easytier.jni;

/** Native methods provided by the bundled EasyTier 2.6.4 Android build. */
public final class EasyTierJNI {
    static {
        System.loadLibrary("easytier_ffi");
        System.loadLibrary("easytier_android_jni");
    }

    private EasyTierJNI() {
    }

    public static native int runNetworkInstance(String configuration);
    public static native int retainNetworkInstance(String[] instanceNames);
    public static native String collectNetworkInfos(int maxLength);
}
