#!/usr/bin/env python3
"""Static regression checks and layout arithmetic. Not a C# compilation or TV test."""
from pathlib import Path
import re, unittest, xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[1]
HOST=ROOT/'dotnet-host'

def read(f): return (HOST/f).read_text()

class Checks(unittest.TestCase):
    def test_no_stale_build(self):
        self.assertFalse((HOST/'bin').exists()); self.assertFalse((HOST/'obj').exists())
        self.assertFalse(list(ROOT.rglob('*.tpk')))
    def test_manifest(self):
        root=ET.parse(HOST/'tizen-manifest.xml').getroot()
        self.assertEqual(root.attrib['package'],'org.luziberto.pcsxtizen')
        self.assertIn('internet',(HOST/'tizen-manifest.xml').read_text())
        ET.parse(HOST/'PcsxTizenTv.csproj');ET.parse(ROOT/'tests/PortableTests.csproj')
    def test_scan_only_worker(self):
        s=read('Program.cs'); self.assertEqual(s.count('.ListGames()'),1)
        worker=s[s.index('private void RequestLibraryScan'):s.index('private void ReloadAfterNetEdit')]
        for token in ['new System.Threading.Thread','session.ListGames()','PostAndWakeUp','version == _scanVersion','_scanPending']: self.assertIn(token,worker)
    def test_cover_uses_pixmap_not_file_url(self):
        self.assertNotIn('ResourceUrl = Path.GetFullPath', read('GamePickerView.cs'))
        self.assertIn('CoverArtUi.Apply', read('GamePickerView.Shelf.cs'))
        ui = read('CoverArtUi.cs')
        self.assertIn('CoverArtPixmap', ui)
        self.assertNotIn('Path.GetFullPath(path)', ui)
        self.assertIn('BindFromFileAsync', read('CoverArtPixmap.cs'))
    def test_cover_worker(self):
        s=read('CoverArtDownloader.cs')
        for token in ['CompareExchange(ref _busy','120_000','CancellationTokenSource','RomFetchPolicy.MaxCoverBytes','PostAndWakeUp','onProgress']: self.assertIn(token,s)
        self.assertIn('MaxResponseContentBufferSize = MaxCoverBytes',read('RomFetchPolicy.cs'))
        self.assertNotIn('MaxPerRun',s)
    def test_atomic_cache(self):
        s=read('CoverArtRaster.cs'); self.assertIn('File.Move(temp, path, true)',s);self.assertIn('Image.Identify(bytes)',s)
        c=read('NetCoverCache.cs'); self.assertIn('HasBoxCache(entry)',c); self.assertIn('f.Seek(-12',c)
    def test_no_cover_purge(self):
        self.assertIn('^[0-9a-f]{8}$',read('RomSmartCache.cs'))
    def test_streamed_rom(self):
        s=read('RomNetMaterializer.cs'); self.assertNotIn('GetByteArrayAsync',s)
        for token in ['ResponseHeadersRead','256 * 1024','File.Move(temp, destination, true)','CancellationToken','complete-v2']: self.assertIn(token,s)
        self.assertIn('!_networkPreparing',read('Program.cs'))
    def test_navigation_contract(self):
        s=read('GamePickerView.cs'); p=read('Program.cs')
        for token in ['PageCount = 6','PageCovers = 3','PageStorage = 4','PageMenu = 5','PageCovers => 6','PageMenu => 6','PageStorage => 7','PageNet => 5','PageVideo => VideoPageSize','VideoPageSize = 7','TabStorage']: self.assertIn(token,s)
        self.assertIn('ShowPage(5)',p);self.assertIn('IsAboutOpen',p)
        self.assertIn('onlySelected: true',p);self.assertIn('onlySelected: false',p)
    def test_shelf_tools(self):
        shelf=read('GamePickerView.Shelf.cs')
        self.assertNotIn('_toolsOpen',shelf)
        self.assertIn('row.Ellipsis = false',shelf)
        def bounds(key):
            match = re.search(r'Place\(_shelf, '+key+r', (\d+), \d+, (\d+),',shelf)
            return tuple(map(int,match.groups()))
        letters = re.search(r'Place\(_shelf, letter, (\d+) \+ i \* (\d+), \d+, (\d+),',shelf)
        start,step,width=map(int,letters.groups())
        controls=[]
        controls.extend((start+i*step,width) for i in range(27))
        controls.extend(bounds(key) for key in ['_pageUp','_position','_pageDown'])
        self.assertIn('label.Ellipsis = false', shelf)
        self.assertIn('_name.MultiLine = true', shelf)
        self.assertNotIn('UiStrings.TabNet', shelf)
        for scale in [2/3,1,2]:
            edge=0
            for x,w in controls:
                self.assertGreater(int(x*scale),edge)
                edge=int(x*scale)+int(w*scale)
            self.assertLessEqual(edge,1824*scale)
            for left,right,end in [(1430,1620,1824),(1252,1442,1646)]:
                self.assertLessEqual(int(left*scale)+int(176*scale),int(right*scale))
                self.assertLessEqual(int(right*scale)+int(204*scale),int(end*scale))
            self.assertGreaterEqual(int(86*scale),2*30*scale*1.35)
            self.assertGreaterEqual(int(36*scale),23*scale*1.4)
    def test_layout_arithmetic(self):
        # Exact main-library geometry formulas mirrored from Layout. Bounds only, not a rendering test.
        for w,h in [(1280,720),(1920,1080),(3840,2160),(1366,768)]:
            body=h-108-56;m=max(24,w//32);lw=min(860,max(360,int(w*.44)))
            row=max(25,min(72,(body-32)//11-4)); self.assertLessEqual(120+11*(row+4)-4,h-56)
            for aw,ah in [(440,440),(400,520),(814,520)]:
                sc=min(int(w*.44)/aw,body*.62/ah);pw=max(160,int(aw*sc));ph=max(160,int(ah*sc));x=lw+2*m+max(0,(w-lw-3*m-pw)//2);y=108+max(20,(body-ph)//2-48)
                self.assertLessEqual(x+pw,w);self.assertLessEqual(y+ph+12+70+42,h-56)
            for n in [4,5,6,7]:
                oh=max(32,min(82,(body-48)//n-8)); self.assertLessEqual(128+n*(oh+8)-8,h-56)
    def test_source_delimiters(self):
        try:
            from pygments import lex
            from pygments.lexers.dotnet import CSharpLexer
            from pygments.token import Punctuation
        except ImportError: self.skipTest('optional Pygments lexer not available')
        for file in HOST.glob('*.cs'):
            stack=[]
            for typ,val in lex(file.read_text(),CSharpLexer()):
                if typ not in Punctuation: continue
                for ch in val:
                    if ch in '([{':stack.append(ch)
                    elif ch in ')]}':
                        self.assertTrue(stack and stack.pop()=={"}":"{", "]":"[", ")":"("}[ch],str(file))
            self.assertFalse(stack,str(file))

if __name__=='__main__':unittest.main(verbosity=2)
