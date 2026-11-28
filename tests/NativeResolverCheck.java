package local.lanmirror.douyin;

import java.nio.file.Files;
import java.nio.file.Paths;
import org.json.JSONObject;

// Executes the exact reused parser on Android, independently of screen-sharing and UI navigation.
public class NativeResolverCheck {
    public static void main(String[] args) throws Exception {
        try { verify(args); }
        catch (Exception | AssertionError error) {
            System.out.println("FAIL " + error.getClass().getSimpleName() + ": " + error.getMessage());
            System.exit(1);
        }
    }
    private static void verify(String[] args) throws Exception {
        JSONObject config = new JSONObject(new String(Files.readAllBytes(Paths.get(args[0])), "UTF-8"));
        MediaResolver.Work work = DouyinResolver.resolve(args[1], config);
        if (!work.id.equals(args[2]) || work.urls.size() != Integer.parseInt(args[3])) throw new AssertionError("Wrong work or incomplete gallery");
        JSONObject result = NativeDouyin.manifest(work);
        Files.write(Paths.get(args[4]), result.toString().getBytes("UTF-8"));
        System.out.println("PASS native resolver id=" + work.id + " kind=" + result.getString("kind") + " files=" + work.urls.size());
    }
}
