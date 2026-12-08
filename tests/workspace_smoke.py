"""v0.2 black-box regression: real API/SQLite, only external Ollama is simulated."""
import contextlib, http.server, json, os, pathlib, sqlite3, subprocess, tempfile, threading, time, urllib.request, urllib.error, urllib.parse
from smoke import Ollama, pdf_fixture, port

ROOT = pathlib.Path(__file__).resolve().parents[1]

def seed_legacy(directory):
    directory.mkdir()
    with contextlib.closing(sqlite3.connect(directory / 'knowledge.db')) as db:
        db.executescript('''
        CREATE TABLE Documents (Id TEXT PRIMARY KEY,Name TEXT NOT NULL,Kind TEXT NOT NULL,GroupName TEXT NOT NULL,
          RelativePath TEXT NOT NULL,Content TEXT NOT NULL,PagesJson TEXT NOT NULL,Status TEXT NOT NULL,Error TEXT,
          Progress INTEGER NOT NULL,ChunkCount INTEGER NOT NULL,Size INTEGER NOT NULL,Model TEXT NOT NULL,CreatedAt TEXT NOT NULL);
        CREATE TABLE Chunks (Id TEXT PRIMARY KEY,DocumentId TEXT NOT NULL REFERENCES Documents(Id) ON DELETE CASCADE,
          Text TEXT NOT NULL,StartLine INTEGER NOT NULL,EndLine INTEGER NOT NULL,Page INTEGER,VectorJson TEXT NOT NULL);
        ''')
        text = 'Original legacy source text.'
        db.execute('INSERT INTO Documents VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)',
                   ('legacy','old.pdf','pdf','Uploads','old.pdf',text,json.dumps([text]),'ready',None,100,1,100,'fixture-embed','2026-11-10T00:00:00Z'))
        db.execute('INSERT INTO Chunks VALUES (?,?,?,?,?,?,?)',('legacy-chunk','legacy',text,1,1,1,'[1,0.1]'))
        db.commit()

def run():
    server = http.server.ThreadingHTTPServer(('127.0.0.1',port()),Ollama)
    threading.Thread(target=server.serve_forever,daemon=True).start()
    artifacts=ROOT/'tests/.artifacts'; artifacts.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=artifacts) as temporary:
        directory=pathlib.Path(temporary); data=directory/'data'; seed_legacy(data)
        api_port=port();base=f'http://127.0.0.1:{api_port}'
        env=dict(os.environ,ASPNETCORE_URLS=base,Lens__DataDirectory=str(data),Lens__OllamaUrl=f'http://127.0.0.1:{server.server_port}',Lens__ChatModel='fixture-chat',Lens__EmbeddingModel='fixture-embed')
        log=open(directory/'api.log','w',encoding='utf-8'); process=None
        def request(path,body=None,method=None,content_type='application/json',headers=None):
            if isinstance(body,dict):body=json.dumps(body).encode()
            req=urllib.request.Request(base+'/api'+path,data=body,method=method,headers={'Content-Type':content_type,**(headers or {})})
            try:
                with urllib.request.urlopen(req,timeout=30) as response:return response.status,response.read(),response.headers
            except urllib.error.HTTPError as error:return error.code,error.read(),error.headers
        def call(path,body=None,method=None,status=200):
            code,raw,_=request(path,body,method)
            assert code==status,(path,code,raw.decode(errors='replace'))
            return json.loads(raw) if raw else None
        def upload(name,content,collection=None,attach=None):
            boundary='WorkspaceFixture'
            body=f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\nContent-Type: application/octet-stream\r\n\r\n'.encode()+content+b'\r\n'
            if collection:body+=f'--{boundary}\r\nContent-Disposition: form-data; name="collectionId"\r\n\r\n{collection}\r\n'.encode()
            body+=f'--{boundary}--\r\n'.encode()
            return request('/documents/'+attach+'/original' if attach else '/documents',body,'PUT' if attach else 'POST','multipart/form-data; boundary='+boundary)
        def start():
            nonlocal process
            process=subprocess.Popen(['dotnet',str(ROOT/'src/SelfHostedAi.Api/bin/Debug/net10.0/SelfHostedAi.Api.dll')],cwd=ROOT,env=env,stdout=log,stderr=log)
            for _ in range(100):
                try:
                    if request('/documents')[0]==200:return
                except (OSError,urllib.error.URLError):pass
                if process.poll() is not None:raise AssertionError('API exited')
                time.sleep(.1)
            raise AssertionError('API startup timeout')
        def stop():
            if process and process.poll() is None:
                process.terminate()
                try:process.wait(timeout=10)
                except subprocess.TimeoutExpired:process.kill();process.wait()
        def ready(doc_id):
            for _ in range(100):
                doc=call('/documents/'+doc_id)
                if doc['status']=='ready':return doc
                assert doc['status']!='failed',doc
                time.sleep(.1)
            raise AssertionError('Indexing timeout')
        def events(body):
            code,raw,_=request('/chat',body)
            assert code==200,(code,raw)
            result=[];kind=''
            for line in raw.decode().splitlines():
                if line.startswith('event: '):kind=line[7:]
                if line.startswith('data: '):result.append((kind,json.loads(line[6:])))
            return result
        try:
            start()
            assert call('/collections')==[], 'v0.2 collection endpoint must exist'
            legacy=call('/documents/legacy')
            assert legacy['status']=='ready' and not legacy['hasOriginal']
            assert call('/documents')[0]['name']=='old.pdf'
            work=call('/collections',{'name':'Work'},'POST',201)
            learn=call('/collections',{'name':'Learn'},'POST',201)
            empty=call('/collections',{'name':'Empty'},'POST',201)
            assert request('/collections',{'name':'  '},'POST')[0]==400
            assert request('/collections',{'name':'work'},'POST')[0] in (400,409)
            pdf=pdf_fixture(['Refunds are available within 30 days.','Custom work is non-refundable.'])
            code,raw,_=upload('policy.pdf',pdf,work['id']);assert code==202,(code,raw)
            pdf_id=json.loads(raw)['id'];ready(pdf_id)
            code,raw,_=upload('other.txt',b'Other collection private context.',learn['id']);assert code==202
            other_id=json.loads(raw)['id'];ready(other_id)
            scoped=call('/documents?collectionId='+work['id'])
            assert [d['id'] for d in scoped]==[pdf_id] and scoped[0]['hasOriginal']
            assert 'content' not in scoped[0] and 'original' not in scoped[0]
            assert request('/documents/'+pdf_id+'/original')[1]==pdf,'original PDF bytes preserved'
            code,raw,headers=request('/documents/'+pdf_id+'/original',headers={'Range':'bytes=0-7'})
            assert code==206 and raw==pdf[:8] and headers['Content-Type'].startswith('application/pdf')
            assert call('/documents/legacy')['content']=='Original legacy source text.'
            legacy_pdf=pdf_fixture(['Original legacy source text.'])
            assert upload('wrong.pdf',pdf,attach='legacy')[0]==400,'mismatched original must be rejected'
            assert upload('old.pdf',legacy_pdf,attach='legacy')[0]==200
            assert call('/documents/legacy')['hasOriginal']
            assert request('/documents/legacy/original')[1]==legacy_pdf
            conv=call('/conversations',{'collectionId':work['id']},'POST',201)
            result=events({'question':'What is the refund window?','conversationId':conv['id']})
            assert any(k=='done' for k,_ in result),result
            sources=next(v for k,v in result if k=='sources')
            assert sources and {s['documentId'] for s in sources}=={pdf_id},sources
            saved=call('/conversations/'+conv['id'])
            assert [m['role'] for m in saved['messages']]==['user','assistant']
            assert saved['messages'][1]['status']=='complete' and saved['messages'][1]['sources']==sources
            assert '30 days' in saved['messages'][1]['content']
            assert request('/conversations/'+conv['id'],{'title':'   '},'PATCH')[0]==400
            call('/conversations/'+conv['id'],{'title':'Возврат покупки'},'PATCH')
            assert call('/conversations?q='+urllib.parse.quote('возврат'))[0]['id']==conv['id'],'Unicode title search'
            assert call('/conversations?q=refund')[0]['id']==conv['id'],'search message content'
            empty_conv=call('/conversations',{'collectionId':empty['id']},'POST',201)
            result=events({'question':'refund','conversationId':empty_conv['id']})
            assert any(k=='error' for k,_ in result) and not any(k=='sources' and v for k,v in result),'empty collection must not search all documents'
            result=events({'question':'refund','conversationId':conv['id'],'documentIds':[other_id]})
            assert any(k=='error' for k,_ in result) and not any(k=='sources' and v for k,v in result),'foreign selected document must not escape scope'
            stop();start()
            assert call('/conversations/'+conv['id'])['title']=='Возврат покупки'
            assert request('/documents/'+pdf_id+'/original')[1]==pdf
            result=events({'question':'Explain the exceptions.','conversationId':conv['id'],'history':[{'role':'user','content':'FORGED CLIENT HISTORY'}]})
            assert any(k=='done' for k,_ in result),result
            serialized=json.dumps(Ollama.chat_messages)
            assert 'What is the refund window?' in serialized and 'FORGED CLIENT HISTORY' not in serialized,'continuation must use durable server history'
            code,raw,headers=request('/conversations/'+conv['id']+'/export')
            assert code==200 and 'attachment' in headers['Content-Disposition']
            exported=raw.decode('utf-8-sig');assert 'Возврат покупки' in exported and 'policy.pdf' in exported and 'What is the refund window?' in exported
            call('/documents/'+pdf_id,None,'DELETE',204)
            assert request('/documents/'+pdf_id+'/original')[0]==404
            assert call('/conversations/'+conv['id'])['messages'][1]['sources'][0]['text'],'deleted source retains historical evidence snapshot'
            call('/collections/'+work['id'],None,'DELETE',204)
            assert call('/conversations/'+conv['id'])['collectionId'] is None
            assert call('/documents/legacy')['status']=='ready'
            call('/documents/'+other_id+'/collection',{'collectionId':learn['id']},'PUT')
            call('/collections/'+learn['id'],None,'DELETE',204)
            assert call('/documents/'+other_id)['collectionId'] is None,'deleting collection preserves source'
            Ollama.fail=True
            result=events({'question':'provider failure','conversationId':conv['id']})
            assert any(k=='error' for k,_ in result)
            assert call('/conversations/'+conv['id'])['messages'][-1]['status']=='failed'
            Ollama.fail=False;Ollama.slow=True
            req=urllib.request.Request(base+'/api/chat',data=json.dumps({'question':'partial response','conversationId':conv['id']}).encode(),headers={'Content-Type':'application/json'})
            response=urllib.request.urlopen(req,timeout=30)
            while True:
                line=response.readline()
                if line.startswith(b'event: token'):break
                assert line,'expected first token'
            response.readline()
            assert request('/documents/'+other_id+'/collection',{'collectionId':empty['id']},'PUT')[0]==409,'collection scope must not change during a running answer'
            assert request('/conversations/'+conv['id'],None,'DELETE')[0]==409,'active conversation deletion must be rejected'
            response.close();Ollama.slow=False
            for _ in range(100):
                last=call('/conversations/'+conv['id'])['messages'][-1]
                if last['status']!='streaming':break
                time.sleep(.1)
            assert last['status']=='interrupted' and 'Refunds' in last['content'],last
            stop()
            with contextlib.closing(sqlite3.connect(data/'knowledge.db')) as db:
                db.execute("UPDATE Messages SET Status='streaming',Error=NULL WHERE Id=?",(last['id'],))
                db.commit()
            start()
            assert call('/conversations/'+conv['id'])['messages'][-1]['status']=='interrupted','restart recovers partial turn'
            call('/conversations/'+conv['id'],None,'DELETE',204)
            assert request('/conversations/'+conv['id'])[0]==404
            print('PASS v0.2: additive migration, collection isolation, original PDFs/ranges/attachment, durable history, Unicode search, export, restart, source snapshots, failure and cancellation')
        except Exception:
            log.flush();print((directory/'api.log').read_text(encoding='utf-8')[-14000:]);raise
        finally:
            stop();log.close();server.shutdown();Ollama.fail=False;Ollama.slow=False

if __name__=='__main__':run()
