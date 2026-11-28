import android.media.MediaCodecInfo;
import android.media.MediaCodecList;

public class VideoCapabilityCheck {
    public static void main(String[] args) {
        for (MediaCodecInfo info : new MediaCodecList(MediaCodecList.ALL_CODECS).getCodecInfos()) {
            if (!info.isEncoder() || info.isSoftwareOnly()) continue;
            for (String type : info.getSupportedTypes()) {
                if (!type.equalsIgnoreCase("video/avc")) continue;
                MediaCodecInfo.VideoCapabilities video = info.getCapabilitiesForType(type).getVideoCapabilities();
                System.out.println(info.getName() + " square1280_60fps=" + video.areSizeAndRateSupported(1280, 1280, 60)
                    + " square1280_30fps=" + video.areSizeAndRateSupported(1280, 1280, 30));
            }
        }
    }
}
