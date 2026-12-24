"""The TikTok version of a finished short: the whole picture smaller and higher, above TikTok's caption and beside
its buttons, on a dark blur of itself. No 3D again; the sound is copied.
python tiktok_frame.py <short.mp4> <out.mp4>. Needs ffmpeg and Pillow."""
import subprocess,sys,tempfile
from PIL import Image,ImageDraw,ImageFilter
W,H=1080,1920;K=.8;X,Y=40,-10;SOFT=36   # last line of the picture at 1410; TikTok hides about 1436 and below, and x over 940 on the right
w,h=int(W*K)//2*2,int(H*K)//2*2
src,dst=sys.argv[1:3]
with tempfile.TemporaryDirectory() as t:
    m=Image.new('L',(w,h),0);ImageDraw.Draw(m).rectangle((SOFT/2,0,w-SOFT/2,h-SOFT),fill=255);m.filter(ImageFilter.GaussianBlur(SOFT/4)).save(t+'/m.png')
    subprocess.run(['ffmpeg','-y','-loglevel','error','-i',src,'-loop','1','-i',t+'/m.png','-filter_complex',
        f'[0:v]split[a][b];[a]scale=136:240,gblur=sigma=9,scale={W}:{H}:flags=bicubic,lutyuv=y=16+(val-16)*0.55,setsar=1[bg];[b]scale={w}:{h}:flags=lanczos,format=yuva420p[f];[1:v]format=gray[m];[f][m]alphamerge[c];[bg][c]overlay={X}:{Y}:shortest=1,format=yuv420p[v]',
        '-map','[v]','-map','0:a','-c:v','libx264','-preset','medium','-crf','18','-c:a','copy','-movflags','+faststart',dst],check=True)
