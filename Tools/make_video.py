# Montage of frames recorded with  FluidSandbox.exe -video <dir> -videoscene 0|1 -videoevery 2
# Frames are saved every 2nd sim frame (sim runs 60 frames per sim second), so 30 saved frames = 1 sim second.
# Usage: python Tools/make_video.py <engine frames dir> <stream frames dir> <out.mp4>
import os, subprocess, sys, tempfile
import imageio_ffmpeg

FF = imageio_ffmpeg.get_ffmpeg_exe()
FONT = "C\\:/Windows/Fonts/arialbd.ttf"
FPS = 30

v0, v1, out = sys.argv[1], sys.argv[2], sys.argv[3]

# (frames dir, first saved frame, last saved frame, speed-up, caption)
PIECES = [
    (v0, 0, 45, 1, "Лава под котлом с водой"),
    (v0, 45, 480, 4, "Лава греет металлическую плиту — вода закипает"),
    (v0, 480, 2100, 5, "Пар из трубы крутит колесо"),
    (v0, 2100, 2250, 3, None),
    (v1, 30, 780, 2, "Тонкая струя воды на лопасти"),
]
XFADE = 0.6

tmp = tempfile.mkdtemp()
clips = []
for i, (d, a, b, k, cap) in enumerate(PIECES):
    if b is None:
        b = len([f for f in os.listdir(d) if f.endswith(".jpg")]) - 1
    n_in = b - a
    vf = f"select='not(mod(n\\,{k}))',setpts=N/{FPS}/TB"
    if cap:
        dur = n_in / k / FPS
        t1 = min(dur - 0.3, 4.0)
        alpha = f"if(lt(t\\,0.4)\\,t/0.4\\,if(lt(t\\,{t1 - 0.4:.2f})\\,1\\,max(0\\,({t1:.2f}-t)/0.4)))"
        vf += (f",drawtext=fontfile='{FONT}':text='{cap}':fontsize=46:fontcolor=white:borderw=3:bordercolor=black@0.6"
               f":x=(w-tw)/2:y=h-110:alpha='{alpha}'")
    clip = os.path.join(tmp, f"c{i}.mp4")
    subprocess.run([FF, "-loglevel", "error", "-y", "-framerate", str(FPS), "-start_number", str(a), "-i",
                    os.path.join(d, "f_%05d.jpg"), "-frames:v", str(n_in // k), "-vf", vf,
                    "-c:v", "libx264", "-crf", "12", "-preset", "fast", "-pix_fmt", "yuv420p", clip], check=True)
    clips.append(clip)

# engine pieces are continuous: plain concat; the stream segment joins with a crossfade
lst = os.path.join(tmp, "a.txt")
with open(lst, "w") as f:
    for c in clips[:-1]:
        f.write(f"file '{c}'\n")
engine = os.path.join(tmp, "engine.mp4")
subprocess.run([FF, "-loglevel", "error", "-y", "-f", "concat", "-safe", "0", "-i", lst, "-c", "copy", engine], check=True)
dur = float(subprocess.run([FF, "-i", engine], capture_output=True, text=True).stderr.split("Duration: ")[1].split(",")[0].split(":")[2])
subprocess.run([FF, "-loglevel", "error", "-y", "-i", engine, "-i", clips[-1], "-filter_complex",
                f"[0][1]xfade=transition=fade:duration={XFADE}:offset={dur - XFADE:.3f},fade=t=in:d=0.4,format=yuv420p",
                "-c:v", "libx264", "-crf", "20", "-preset", "slow", "-movflags", "+faststart", out], check=True)
print("done", out)
