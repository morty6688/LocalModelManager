"""Generate reproducible advanced test materials offline. No model output is executed."""
from pathlib import Path
import itertools
import json
import random
import sqlite3

def generate():
    files = {}
    def add(i, prompt, result):
        assert len(result) == 5
        keys = ', '.join(result)
        files[f'pro{i}.txt'] = prompt.strip() + f'\n只输出一个 JSON 对象，字段为 {keys}。答案均为整数，不加解释。'
        files[f'key{i}.json'] = json.dumps(result, ensure_ascii=False)

    code = """def step(n):
    a = [3, 1, 4, 1, 5]
    b = a
    out = 0
    for i in range(n):
        j = (a[-1] + i) % 5
        a[j] = (b[i % 5] + a[j] * 2 + i) % 17
        if i % 3 == 1:
            a = a[1:] + a[:1]
        elif i % 3 == 2:
            b[:] = a[::-1]
        out = (out * 3 + b[-1] - a[0]) % 101
    return out"""
    # Only this constant, hand-written example runs during generation.
    ns = {}
    exec(code, ns)
    add(1, '按 Python 3 语义推算下列代码。每次独立调用 step(n)，键 n数字 对应该次返回值。\n'+code,
        {f'n{n}': ns['step'](n) for n in [3, 5, 7, 10, 13]})

    items = [(4,9),(6,16),(3,8),(5,14),(7,18),(2,6),(5,15),(3,10),(6,17),(4,11)]
    opts = []
    for mask in itertools.product([0,1],repeat=10):
        a,b,c,d,e,f,g,h,i,j = mask
        if c>a or g>b or i>d or f+e>1 or h+j>1 or (j and not (c or e)):
            continue
        opts.append(tuple(sum(m*v for m,v in zip(mask,side)) for side in zip(*items)))
    add(2, '每件至多选一次，数据为物品、重量、价值。C 要求 A，G 要求 B，I 要求 D，F 与 E 互斥，H 与 J 互斥，J 至少需要 C 或 E 之一。求每个容量上限下可获得的最大总价值，键 w数字 表示容量。允许不装满。\n'+
        '\n'.join(f'{chr(65+k)} {w} {v}' for k,(w,v) in enumerate(items)),
        {f'w{cap}':max(v for w,v in opts if w<=cap) for cap in [10,14,17,20,23]})

    sql = """CREATE TABLE t(id INT, k TEXT, rev INT, v INT);
INSERT INTO t VALUES (1,'a',1,9),(2,'a',2,4),(3,'b',3,7),(4,'c',2,NULL),
(5,'b',3,2),(6,'d',1,8),(7,'d',4,NULL),(8,'e',1,4),(9,'f',5,6),(10,'e',2,2);
CREATE TABLE m(k TEXT, w INT);
INSERT INTO m VALUES ('a',3),('a',2),('b',4),('c',2),('d',9),('e',NULL);"""
    query = """WITH x AS (SELECT *,ROW_NUMBER() OVER(PARTITION BY k ORDER BY rev DESC,id DESC) AS r FROM t),
y AS (SELECT x.id, x.v, COALESCE(m.w,1)*x.v AS cost FROM x LEFT JOIN m ON x.k=m.k WHERE r=1),
z AS (SELECT *,SUM(cost) OVER(ORDER BY v,id ROWS UNBOUNDED PRECEDING) AS s FROM y)
SELECT COUNT(*) AS rows_n, COUNT(cost) AS nonnull, SUM(DISTINCT cost) AS distinct_sum,
SUM(cost) AS total, SUM(s) AS cumulative FROM z;"""
    # Make window order independent of join plan.
    query = query.replace('v,id ROWS','v,id,cost ROWS')
    db=sqlite3.connect(':memory:')
    db.executescript(sql)
    cur=db.execute(query)
    add(3,'推算 SQLite 查询结果。键名对应最终查询的五个列别名。\n'+sql+'\n'+query,
        dict(zip([x[0] for x in cur.description],cur.fetchone())))
    db.close()

    edges=[('A','B',5),('A','C',11),('B','D',3),('B','E',13),('C','D',1),('C','F',11),('D','E',2),('D','G',21),('E','F',1),('E','G',10),('F','G',4),('B','F',14)]
    def shortest(ban):
        def visit(at,used):
            if at=='G':
                return 0 if used else 10**5
            return min([10**5]+[price+visit(y,used or cut) for x,y,w in edges if x==at and ban!=x+y
                       for cut,price in [(False,w),(True,w//2)] if not(cut and (used or x=='A' or y=='G'))])
        return visit('A',False)
    add(4,'有向无环图，从 A 到 G 必须恰好使用一次半价券，折后向下取整，起点出边和终点入边不可用券。每条边写作 起点终点:原价。求最小花费，base 为原图，其余键表示单独删除对应一条边后重新优化。各问相互独立。\n'+
        ' '.join(x+y+':'+str(w) for x,y,w in edges),{b:shortest(b) for b in ('base','AB','BD','EF','FG')})

    for i,n in [(5,325),(6,1190),(7,2120)]:
        rng=random.Random(6720+i)
        rows=[]
        for k in range(n):
            rows.append(f"账户 X{rng.randrange(200,999)} 项目 P{rng.randrange(100,999)} 版本 {rng.randrange(1,10)} 正式 数值 {rng.randrange(100,999)}")
        target=f'X{110+i}'
        projects=rng.sample(range(100,999),5)
        answers={}
        positions=iter(rng.sample(range(1,n-1),25))
        for j,p in enumerate(projects):
            ids=sorted(next(positions) for _ in range(5))
            revs=[7,3,6,9,4] if i==5 else [4,8,5,8,9]
            if i==7:revs=[5,7,4,8,9]
            types=['正式','正式','草稿','作废','正式'] if i==5 else ['正式','正式','正式','正式','草稿']
            if i==7:types=['正式','正式','作废','正式','正式']
            ordered=list(zip(revs,types))
            rng.shuffle(ordered)
            revs,types=zip(*ordered)
            versions={}
            for idx,rev,kind in zip(ids,revs,types):
                value=rng.randrange(100,999)
                rows[idx]=f'账户 {target} 项目 P{p} 版本 {rev} {kind} 数值 {value}'
                if kind=='正式':versions[rev]=value
            if i==7: answers[f'P{p}']=versions[9]-versions[7]
            elif i==6: answers[f'P{p}']=versions[8]-versions[5]
            else: answers[f'P{p}']=versions[7]
        rule={5:'返回各项目最大正式版本的数值。草稿和作废行无效。',
              6:'同版本最后出现的正式行有效。返回最新正式版本的数值减去次新正式版本的数值（按不同版本号排序）。忽略草稿。',
              7:'只采纳正式行，版本 8 全部回滚，忽略草稿和作废行。返回回滚后最大版本的数值减去次大版本的数值，保留正负号。'}[i]
        add(i,f'仅核对账户 {target}。各项目独立按版本号处理。{rule}\n'+'\n'.join(rows)+
            f'\n只处理账户 {target}。{rule}',answers)
    return files

if __name__=='__main__':
    for name,text in generate().items():
        (Path(__file__).parent/'AbilitySuite'/name).write_bytes(text.encode())
