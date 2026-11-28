/*
 * A-Bogus port of F2 by JohnserfSeed, Apache-2.0.
 * Source: f2/utils/crypto/bytedance/abogus.py
 * Commit: 62f01b95c1afb772d8cde5a4235c700b016155e8
 * Changes: Java port, only the GET detail signing path. License in assets/F2-LICENSE.
 */
package local.lanmirror.douyin;

import java.nio.charset.StandardCharsets;
import java.util.concurrent.ThreadLocalRandom;

final class DouyinSigner {
    private static final String ALPHABET = "Dkdpgh2ZmsQB80/MfvV36XI1R45-WUAlEixNLwoqYTOPuzKFjJnry79HbGcaStCe";
    private static final String UA_ALPHABET = "ckdp1h4ZKsUB80/Mfvw36XIgR25+WQAlEi7NLboqYTOPuzmFjJnryx9HVGDaStCe";
    private static final int[] SORT = {18,20,52,26,30,34,58,38,40,53,42,21,27,54,55,31,35,57,39,41,43,22,28,32,60,36,23,29,33,37,44,45,59,46,47,48,49,50,24,25,65,66,70,71};
    private static final int[] XOR = {18,20,26,30,34,38,40,42,21,27,31,35,39,41,43,22,28,32,36,23,29,33,37,44,45,46,47,48,49,50,24,25,52,53,54,55,57,58,59,60,65,66,70,71};
    private static final int[] BOX = {
        121,243,55,234,103,36,47,228,30,231,106,6,115,95,78,101,250,207,198,50,
        139,227,220,105,97,143,34,28,194,215,18,100,159,160,43,8,169,217,180,120,
        247,45,90,11,27,197,46,3,84,72,5,68,62,56,221,75,144,79,73,161,
        178,81,64,187,134,117,186,118,16,241,130,71,89,147,122,129,65,40,88,150,
        110,219,199,255,181,254,48,4,195,248,208,32,116,167,69,201,17,124,125,104,
        96,83,80,127,236,108,154,126,204,15,20,135,112,158,13,1,188,164,210,237,
        222,98,212,77,253,42,170,202,26,22,29,182,251,10,173,152,58,138,54,141,
        185,33,157,31,252,132,233,235,102,196,191,223,240,148,39,123,92,82,128,109,
        57,24,38,113,209,245,2,119,153,229,189,214,230,174,232,63,52,205,86,140,
        66,175,111,171,246,133,238,193,99,60,74,91,225,51,76,37,145,211,166,151,
        213,206,0,200,244,176,218,44,184,172,49,216,93,168,53,21,183,41,67,85,
        224,155,226,242,87,177,146,70,190,12,162,19,137,114,25,165,163,192,23,59,
        9,94,179,107,35,7,142,131,239,203,149,136,61,249,14,156};

    static String sign(String query, String ua) {
        ThreadLocalRandom random = ThreadLocalRandom.current();
        int width = random.nextInt(1024,1921), height = random.nextInt(768,1081);
        String fp = width+"|"+height+"|"+(width+random.nextInt(24,33))+"|"+(height+random.nextInt(75,91))
            +"|0|"+(random.nextBoolean()?0:30)+"|0|0|"+random.nextInt(1024,1921)+"|"+random.nextInt(768,1081)
            +"|"+random.nextInt(1280,1921)+"|"+random.nextInt(800,1081)+"|"+width+"|"+height+"|24|24|Win32";
        long start = System.currentTimeMillis();
        return sign(query, ua, fp, start, start, new int[]{random.nextInt(10000),random.nextInt(10000),random.nextInt(10000)});
    }

    // Fixed clock/fingerprint/random inputs support differential tests against the Python original.
    static String sign(String query, String ua, String fp, long start, long end, int[] random) {
        byte[] hash = Sm3.digest(Sm3.digest((query+"cus").getBytes(StandardCharsets.UTF_8)));
        byte[] body = Sm3.digest(Sm3.digest("cus".getBytes(StandardCharsets.UTF_8)));
        byte[] uaHash = Sm3.digest(encode(rc4(ua), UA_ALPHABET).getBytes(StandardCharsets.UTF_8));
        int[] fields = new int[72];
        fields[18]=44; fields[30]=0; fields[31]=1; fields[37]=14;
        fields[38]=hash[21]&255; fields[39]=hash[22]&255;
        fields[40]=body[21]&255; fields[41]=body[22]&255;
        fields[42]=uaHash[23]&255; fields[43]=uaHash[24]&255;
        time(fields,20,24,start); time(fields,44,49,end);
        fields[48]=3; fields[57]=6383&255; fields[58]=6383>>>8;
        fields[65]=fp.length();
        int[] values = new int[SORT.length+fp.length()+1];
        for (int i=0; i<SORT.length; i++) values[i]=fields[SORT[i]];
        for (int i=0; i<fp.length(); i++) values[SORT.length+i]=fp.charAt(i);
        int checksum=0;
        for (int i:XOR) checksum ^= fields[i];
        values[values.length-1]=checksum;
        int[] box=BOX.clone(); int b=box[1], initial=0, e=0;
        int[] output=new int[12+values.length];
        for (int i=0; i<3; i++) {
            int r=random[i];
            output[i*4]=((r&255)&170)|1; output[i*4+1]=((r&255)&85)|2;
            output[i*4+2]=((r>>>8)&170)|5; output[i*4+3]=((r>>>8)&85)|40;
        }
        for (int i=0; i<values.length; i++) {
            int sum;
            if (i==0) { initial=box[b]; sum=b+initial; box[1]=initial; box[b]=b; }
            else sum=initial+e;
            // Keep values above 255: the Python source's timestamp limbs and encoder do too.
            output[12+i]=values[i]^box[sum%256];
            e=box[(i+2)%256]; sum=(b+e)%256; initial=box[sum];
            box[sum]=box[(i+2)%256]; box[(i+2)%256]=initial; b=sum;
        }
        return encode(output, ALPHABET);
    }

    private static void time(int[] fields, int offset, int highOffset, long value) {
        for (int i=0;i<4;i++) fields[offset+i]=(int)(value>>>((3-i)*8))&255;
        fields[highOffset]=(int)(value>>>32); fields[highOffset+1]=(int)(value>>>40);
    }
    private static int[] rc4(String text) {
        int[] key={0,1,14}, box=new int[256], result=new int[text.length()];
        for (int i=0;i<256;i++) box[i]=i;
        int j=0;
        for(int i=0;i<256;i++) { j=(j+box[i]+key[i%3])%256; int t=box[i]; box[i]=box[j]; box[j]=t; }
        int i=0; j=0;
        for(int n=0;n<text.length();n++) { i=(i+1)%256; j=(j+box[i])%256; int t=box[i]; box[i]=box[j]; box[j]=t; result[n]=text.charAt(n)^box[(box[i]+box[j])%256]; }
        return result;
    }
    private static String encode(int[] values, String alphabet) {
        StringBuilder result=new StringBuilder();
        for(int i=0;i<values.length;i+=3) {
            int n=values[i]<<16;
            if(i+1<values.length) n|=values[i+1]<<8;
            if(i+2<values.length) n|=values[i+2];
            result.append(alphabet.charAt((n&0xfc0000)>>>18));
            result.append(alphabet.charAt((n&0x03f000)>>>12));
            if(i+1<values.length) result.append(alphabet.charAt((n&0x0fc0)>>>6));
            if(i+2<values.length) result.append(alphabet.charAt(n&0x3f));
        }
        while(result.length()%4!=0) result.append('=');
        return result.toString();
    }
}

