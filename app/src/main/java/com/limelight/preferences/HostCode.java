package com.limelight.preferences;

import java.net.URI;
import java.net.URISyntaxException;

final class HostCode {
    private HostCode() {}

    static String parse(String value) {
        if (value.length() > 300) {
            return null;
        }
        try {
            URI uri = new URI(value.trim());
            if (!"nnyc".equalsIgnoreCase(uri.getScheme()) || uri.getHost() == null ||
                    uri.getRawUserInfo() != null || uri.getRawQuery() != null ||
                    uri.getRawFragment() != null || !"/v1".equals(uri.getRawPath()) ||
                    uri.getPort() < 1 || uri.getPort() > 65535) {
                return null;
            }
            return uri.getRawAuthority();
        } catch (URISyntaxException e) {
            return null;
        }
    }
}
