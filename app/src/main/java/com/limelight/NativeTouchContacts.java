package com.limelight;

// Android assigns pointer IDs in the range 0..31, independent of their event index.
final class NativeTouchContacts {
    private int contacts;

    boolean begin(int id, float x, float y, int width, int height) {
        if (id < 0 || id >= Integer.SIZE || !(x >= 0 && x < width && y >= 0 && y < height) || contains(id)) {
            return false;
        }
        contacts |= 1 << id;
        return true;
    }

    boolean contains(int id) {
        return id >= 0 && id < Integer.SIZE && (contacts & (1 << id)) != 0;
    }

    boolean end(int id) {
        if (!contains(id)) {
            return false;
        }
        contacts &= ~(1 << id);
        return true;
    }

    boolean hasContacts() {
        return contacts != 0;
    }

    void clear() {
        contacts = 0;
    }
}
