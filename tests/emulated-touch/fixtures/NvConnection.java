package com.limelight.nvstream;

import java.util.ArrayList;
import java.util.List;

public class NvConnection {
    public final List<String> buttons = new ArrayList<>();
    public void sendMouseButtonDown(byte button) { buttons.add("down" + button); }
    public void sendMouseButtonUp(byte button) { buttons.add("up" + button); }
    public void sendMouseMove(short x, short y) {}
    public void sendMouseMoveAsMousePosition(short x, short y, short w, short h) {}
    public void sendMousePosition(short x, short y, short w, short h) {}
    public void sendMouseHighResScroll(short scroll) {}
}
