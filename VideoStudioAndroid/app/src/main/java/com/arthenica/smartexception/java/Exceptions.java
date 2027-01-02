package com.arthenica.smartexception.java;

/**
 * 补齐 ffmpegkit 引用的 smart-exception 工具类（min AAR 未打包该依赖）。
 * 仅提供被调用到的两个静态方法，行为与标准异常栈打印一致。
 */
public final class Exceptions {

    private static String rootPackage;

    private Exceptions() {
    }

    public static void registerRootPackage(String packageName) {
        rootPackage = packageName;
    }

    public static String getRootPackage() {
        return rootPackage;
    }

    public static String getStackTraceString(Throwable tr) {
        if (tr == null) {
            return "";
        }
        StringBuilder sb = new StringBuilder();
        java.util.IdentityHashMap<Throwable, Boolean> seen = new java.util.IdentityHashMap<>();
        Throwable t = tr;
        while (t != null && !seen.containsKey(t)) {
            seen.put(t, Boolean.TRUE);
            for (StackTraceElement element : t.getStackTrace()) {
                sb.append(element.toString()).append('\n');
            }
            t = t.getCause();
        }
        return sb.toString();
    }
}
