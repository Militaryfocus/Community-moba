"""Test detection of only the exact existing HTTPS vhost."""
import sys
import unittest
from unittest.mock import patch
from types import SimpleNamespace
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import install_channel as i

class NginxLexer(unittest.TestCase):
    def test_exact_vhost_with_nested_and_quotes(self):
        conf = '''
upstream backend { server 127.0.0.1:8080; }
server { listen 80; server_name moblg.ru; }
server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name www.moblg.ru moblg.ru;
    # } server { listen 443; server_name other.example; }
    location ~ "^/a{3}" { return 200 "}"; }
    location / { return 200 "a; b"; }
}
server { listen 443 ssl; server_name mcp.moblg.ru; }
'''
        matches = i.https_blocks(conf)
        self.assertEqual(len(matches),1)
        self.assertEqual(conf[matches[0][0]],"}")
        self.assertFalse(matches[0][1])
        offset=matches[0][0]
        updated=conf[:offset]+'include '+str(i.SNIPPET)+';\n'+conf[offset:]
        self.assertEqual(i.https_blocks(updated)[0][1],True)

    def test_no_match_if_only_nested_or_other_domain(self):
        self.assertEqual(i.https_blocks('server { listen 443 ssl; server_name mcp.moblg.ru; location / { server_name moblg.ru; }}'),[])
        self.assertEqual(i.https_blocks('server { listen 80; server_name moblg.ru; }'),[])

    def test_multiple_matches_remain_ambiguous(self):
        block='server { listen 443 ssl; server_name moblg.ru; }'
        self.assertEqual(len(i.https_blocks(block+block)),2)

    def test_worker_group_comes_from_runtime_configuration(self):
        with patch.object(i.pwd,"getpwnam",return_value=SimpleNamespace(pw_uid=1002,pw_gid=1012)), patch.object(i.grp,"getgrnam",return_value=SimpleNamespace(gr_gid=1013)):
            self.assertEqual(i.nginx_worker_group("user nginx;\n"),1012)
            self.assertEqual(i.nginx_worker_group("user nginx qa-readers;\n"),1013)
            with self.assertRaises(ValueError):
                i.nginx_worker_group("# user nginx;\n")
            with self.assertRaises(ValueError):
                i.nginx_worker_group("user nginx;\nuser www-data;\n")
        with patch.object(i.pwd,"getpwnam",return_value=SimpleNamespace(pw_uid=0,pw_gid=0)):
            with self.assertRaises(ValueError):
                i.nginx_worker_group("user root;")

    def test_incomplete_block_rejected(self):
        with self.assertRaises(ValueError):
            i.https_blocks('server { listen 443; server_name moblg.ru;')
