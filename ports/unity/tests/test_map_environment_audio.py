import hashlib,json,pathlib,wave,unittest
ROOT=pathlib.Path(__file__).resolve().parents[3]
FOLDER=ROOT/"ports/unity/Art/Map/EnvironmentAudio"
class EnvironmentAudio(unittest.TestCase):
    def test_origin_pcm_and_loop(self):
        rows=json.loads((FOLDER/"environment-audio.json").read_text())
        self.assertEqual(len(rows),8)
        for row in rows:
            p=FOLDER/row["file"]
            self.assertEqual(hashlib.sha256(p.read_bytes()).hexdigest(),row["sha256"])
            with wave.open(str(p),"rb") as w:
                self.assertEqual((w.getnchannels(),w.getsampwidth(),w.getframerate()),(1,2,16000))
                self.assertEqual(w.getnframes(),row["frames"])
                self.assertGreater(w.getnframes(),1000)
                data=w.readframes(w.getnframes())
                if row["loop"]:
                    self.assertLess(abs(int.from_bytes(data[:2],"little",signed=True)-int.from_bytes(data[-2:],"little",signed=True)),2500)
if __name__=="__main__":unittest.main()
