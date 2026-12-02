package com.limelight;

public final class NativeTouchContactsTest {
    private static void check(boolean value, String message) {
        if (!value) throw new AssertionError(message);
    }

    public static void main(String[] args) {
        NativeTouchContacts contacts = new NativeTouchContacts();
        check(!contacts.hasContacts(), "no initial contacts");
        check(contacts.begin(7, 0, 0, 800, 600), "first finger");
        check(contacts.begin(31, 799, 599, 800, 600), "second finger");
        check(!contacts.begin(7, 10, 10, 800, 600), "duplicate down");
        check(!contacts.begin(0, -1, 40, 800, 600), "left letterbox");
        check(!contacts.begin(0, 10, 600, 800, 600), "bottom letterbox");
        check(!contacts.contains(0), "finger from black bar stays ignored on move");
        check(contacts.end(7) && contacts.contains(31), "up preserves other ID");
        check(!contacts.end(7), "duplicate up ignored");
        check(contacts.hasContacts(), "cancellation required for remaining contact");
        contacts.clear();
        check(!contacts.hasContacts(), "successful cancellation resets contacts");
        check(!contacts.contains(31) && !contacts.end(31), "late move and up after cancel ignored");
        check(!contacts.begin(32, 5, 5, 10, 10) && !contacts.begin(-1, 5, 5, 10, 10), "invalid ID");
        check(!contacts.begin(1, 0, 0, 0, 0), "unmeasured video surface");
        check(contacts.begin(31, 1, 1, 10, 10), "ID reusable on next gesture");
        System.out.println("Native touch contact checks passed");
    }
}
