package local.lanmirror.douyin;

import java.util.Arrays;

// SM3 compression and padding; verified against standard and F2/gmssl test vectors.
final class Sm3 {
    static byte[] digest(byte[] input) {
        byte[] data = Arrays.copyOf(input, ((input.length + 9 + 63) / 64) * 64);
        data[input.length] = (byte) 0x80;
        long bits = (long) input.length * 8;
        for (int i = 0; i < 8; i++) data[data.length - 1 - i] = (byte) (bits >>> (8 * i));
        int[] state = {0x7380166f,0x4914b2b9,0x172442d7,0xda8a0600,0xa96f30bc,0x163138aa,0xe38dee4d,0xb0fb0e4e};
        int[] w = new int[68];
        for (int offset = 0; offset < data.length; offset += 64) {
            for (int j = 0; j < 16; j++) {
                int p = offset + j * 4;
                w[j] = (data[p] & 255) << 24 | (data[p+1] & 255) << 16 | (data[p+2] & 255) << 8 | (data[p+3] & 255);
            }
            for (int j = 16; j < 68; j++) {
                int x = w[j-16] ^ w[j-9] ^ Integer.rotateLeft(w[j-3], 15);
                w[j] = x ^ Integer.rotateLeft(x, 15) ^ Integer.rotateLeft(x, 23) ^ Integer.rotateLeft(w[j-13], 7) ^ w[j-6];
            }
            int a=state[0], b=state[1], c=state[2], d=state[3], e=state[4], f=state[5], g=state[6], h=state[7];
            for (int j = 0; j < 64; j++) {
                int a12 = Integer.rotateLeft(a, 12);
                int ss1 = Integer.rotateLeft(a12 + e + Integer.rotateLeft(j < 16 ? 0x79cc4519 : 0x7a879d8a, j), 7);
                int ff = j < 16 ? a ^ b ^ c : (a & b) | (a & c) | (b & c);
                int gg = j < 16 ? e ^ f ^ g : (e & f) | (~e & g);
                int t1 = ff + d + (ss1 ^ a12) + (w[j] ^ w[j+4]);
                int t2 = gg + h + ss1 + w[j];
                d=c; c=Integer.rotateLeft(b,9); b=a; a=t1;
                h=g; g=Integer.rotateLeft(f,19); f=e;
                e=t2 ^ Integer.rotateLeft(t2,9) ^ Integer.rotateLeft(t2,17);
            }
            int[] next = {a,b,c,d,e,f,g,h};
            for (int i = 0; i < 8; i++) state[i] ^= next[i];
        }
        byte[] result = new byte[32];
        for (int i = 0; i < 32; i++) result[i] = (byte) (state[i/4] >>> (24 - (i%4)*8));
        return result;
    }
}

