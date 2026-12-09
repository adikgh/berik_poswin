<?php
	// Жергілікті синхрон: ?a=status | setup | menu | push | state | auto | num_opt
	//  setup — бірінші кіру (сервер, компанияның 4 санды коды, точка) + бүкіл деректі тарту
	//  menu  — менюді (анықтамалықтарды) серверден қайта тарту
	//  push  — офлайн жазбаларды серверге жүктеу (батырма)
	//  state — серверден осы точканың соңғы заказдары мен сменаларын тарту (онлайн → офлайн ауысқанда жалғасу үшін)
	//  auto  — байланыс сапасын тексеріп, жақсы болса push + state (программа өзі шақырады)
	require __DIR__.'/lib.php';

	$a = @$_GET['a'] ?: 'status';
	$in = json_decode(file_get_contents('php://input'), true) ?: $_POST;

	if ($a == 'status') {
		$s = settings();
		$pending = 0; $drafts = 0;
		try {
			ensure_local_cols();
			$pending = (int)@row("SELECT count(*) c FROM retail_orders WHERE paid = 1 AND (synced_at IS NULL OR sync_hash IS NULL)")['c'];
			// Жергілікті кассада басталған (әлі рәсімделмеген) себет: бар болса, программа онлайн режимге өзі ауыспайды
			$drafts = (int)@row("SELECT count(*) c FROM retail_orders o WHERE o.paid = 0 AND EXISTS (SELECT 1 FROM retail_orders_products p WHERE p.order_id = o.id)")['c'];
		} catch (Throwable $e) {}
		out(['ok' => true, 'ver' => APP_VER, 'linked' => !empty($s['token']), 'server' => @$s['server'], 'company_id' => @$s['company_id'], 'branch_id' => @$s['branch_id'],
			'last_push' => @$s['last_push'], 'last_pull' => @$s['last_pull'], 'last_state' => @$s['last_state'], 'pending' => $pending, 'drafts' => $drafts]);
	}

	if ($a == 'setup') {
		$server = trim((string)@$in['server']);
		if (!preg_match('#^https?://[a-z0-9.\-]+(:\d+)?(/.*)?$#i', $server)) fail('bad_server');
		// Сервер ауыстырғанда кіру сәтсіз болса, ескі байланыс сақталып қалады
		$old = settings(); $s = $old; $s['server'] = rtrim($server, '/'); unset($s['token']); save_settings($s);
		$r = api('login.php', ['company_code' => @$in['company_code'], 'branch_id' => (int)@$in['branch_id'], 'device_name' => host_name()]);
		if (!$r['json']) { save_settings($old); fail('no_connection', 502, ['detail' => $r['err']]); }
		if (!@$r['json']['ok']) { save_settings($old); out($r['json'], 400); }
		$s['token'] = $r['json']['token']; $s['device_id'] = $r['json']['device_id'];
		$s['company_id'] = $r['json']['company_id']; $s['branch_id'] = $r['json']['branch_id'];
		save_settings($s);
		$lock = lock();
		$p = pull();
		$p['assets'] = fetch_assets();
		out($p);
	}

	if ($a == 'menu') { $lock = lock(); $p = push(); $r = ['push' => $p] + pull(); if (!is_file(FA_DIR.'/css/all.min.css')) $r['assets'] = fetch_assets(); out($r); }
	if ($a == 'push') { $lock = lock(); out(push()); }
	if ($a == 'state') { $lock = lock(); $p = push(); out(['push' => $p] + state()); }
	if ($a == 'auto') {
		$s = settings();
		if (empty($s['token'])) out(['ok' => false, 'error' => 'not_linked']);
		$n = net_quality();
		if (!$n['good']) out(['ok' => false, 'error' => 'weak_net', 'net' => $n]);
		$lock = lock();
		$r = ['net' => $n] + push();
		// Серверде жасалған/өзгерген заказдар (онлайн режим, QR, курьер статустары) кассаға да келеді
		try { $r['state'] = state(); } catch (Throwable $e) { $r['state'] = ['ok' => false, 'error' => $e->getMessage()]; }
		// Программа жаңарғаннан кейін бір рет менюді (құрылым + анықтамалықтар) қайта тартамыз:
		// сайттағы жаңа бағандар мен кестелер (мысалы, бірнеше касса, акциялар, чек баптауы, аудармалар) кассаға жетеді
		// Админдегі баптаулар (автомат чек, чек түрлері, меню, стоп-лист) 15 минут сайын өзі келеді — «Менюді жаңарту» баспай-ақ (user 2026-11-25)
		if (@$s['pull_ver'] !== APP_VER || strtotime((string)@$s['last_pull']) < time() - 900) { try { $r['pull'] = pull(); } catch (Throwable $e) { $r['pull'] = ['ok' => false, 'error' => $e->getMessage()]; } }
		out($r);
	}
	// Программа мәзірі ▸ «Заказ нөмірі»: компанияның нөмірлеу режимі (серверде company.order_num_mode). Тек интернетпен.
	// body {"num_mode": 0|1} болса жазады, кейін state — касса жаңа шекті (offline_num) бірден алады
	if ($a == 'num_opt') {
		$s = settings();
		if (empty($s['token'])) out(['ok' => false, 'error' => 'not_linked']);
		$set = is_array($in) && array_key_exists('num_mode', $in);
		$r = api('opt.php', $set ? ['num_mode' => (int)$in['num_mode']] : null, 20);
		if (!$r['json']) out(['ok' => false, 'error' => 'no_connection', 'detail' => $r['err'] ?: 'http_'.$r['code']]);
		if (!@$r['json']['ok']) out(['ok' => false, 'error' => @$r['json']['error'] ?: 'http_'.$r['code']]);
		if ($set) { $lock = lock(); try { state(); } catch (Throwable $e) {} }
		$loc = 0; try { $loc = (int)@row("SELECT max(max_num) n FROM offline_num")['n']; } catch (Throwable $e) {}
		out($r['json'] + ['floor' => $loc]);
	}
	// Программа жаңарту Windows 7-де: .NET GitHub-қа TLS арқылы қосыла алмайды, сондықтан PHP curl (OpenSSL) арқылы (2026-12-07)
	if ($a == 'upd_release') {
		$ch = curl_init('https://api.github.com/repos/adikgh/berik_poswin/releases/latest');
		curl_setopt_array($ch, [CURLOPT_RETURNTRANSFER => true, CURLOPT_CONNECTTIMEOUT => 15, CURLOPT_TIMEOUT => 60, CURLOPT_USERAGENT => 'BerikPOS', CURLOPT_FOLLOWLOCATION => true]);
		if (ini_get('curl.cainfo')) curl_setopt($ch, CURLOPT_CAINFO, ini_get('curl.cainfo'));
		$b = curl_exec($ch); $err = curl_error($ch); curl_close($ch);
		$j = json_decode((string)$b, true);
		if (!is_array($j) || empty($j['tag_name'])) fail('no_connection', 502, ['detail' => $err]);
		$url = null; $size = 0;
		foreach ((array)@$j['assets'] as $as) if (preg_match('/\.exe$/i', (string)@$as['name'])) { $url = $as['browser_download_url']; $size = (int)@$as['size']; }
		out(['ok' => true, 'tag' => $j['tag_name'], 'url' => $url, 'size' => $size]);
	}
	if ($a == 'upd_download') {
		$url = (string)@$in['url']; $file = (string)@$in['file'];
		if (!preg_match('#^https://github\.com/adikgh/berik_poswin/releases/download/[^\s]+\.exe$#i', $url) || !preg_match('/\.exe$/i', $file)) fail('bad_input');
		@set_time_limit(1800);
		$fp = fopen($file, 'wb'); if (!$fp) fail('no_file');
		$ch = curl_init($url);
		curl_setopt_array($ch, [CURLOPT_FILE => $fp, CURLOPT_CONNECTTIMEOUT => 15, CURLOPT_TIMEOUT => 1800, CURLOPT_USERAGENT => 'BerikPOS', CURLOPT_FOLLOWLOCATION => true]);
		if (ini_get('curl.cainfo')) curl_setopt($ch, CURLOPT_CAINFO, ini_get('curl.cainfo'));
		$ok = curl_exec($ch); $code = (int)curl_getinfo($ch, CURLINFO_HTTP_CODE); $err = curl_error($ch); curl_close($ch); fclose($fp);
		if (!$ok || $code != 200 || filesize($file) < 1000000) { @unlink($file); fail('no_connection', 502, ['detail' => $err ?: 'HTTP '.$code]); }
		out(['ok' => true, 'size' => filesize($file)]);
	}
	fail('bad_action');


	// ---------- Иконкалар (Font Awesome) ----------
	// Репода жоқ (лицензия), сондықтан бірінші кіргенде серверден бір рет жүктеледі
	function fetch_assets() {
		$s = settings(); $base = rtrim($s['server'], '/').'/assets/pl/fontawesome/';
		$get = function ($u) {
			$ch = curl_init($u);
			curl_setopt_array($ch, [CURLOPT_RETURNTRANSFER => true, CURLOPT_CONNECTTIMEOUT => 8, CURLOPT_TIMEOUT => 120, CURLOPT_FOLLOWLOCATION => true]);
			if (ini_get('curl.cainfo')) curl_setopt($ch, CURLOPT_CAINFO, ini_get('curl.cainfo'));
			$b = curl_exec($ch); $c = curl_getinfo($ch, CURLINFO_HTTP_CODE); curl_close($ch);
			return $c == 200 ? $b : null;
		};
		$css = $get($base.'css/all.min.css');
		if (!$css) return ['ok' => false];
		@mkdir(FA_DIR.'/css', 0777, true); @mkdir(FA_DIR.'/webfonts', 0777, true);
		$n = 0;
		preg_match_all('#url\(["\']?\.\./webfonts/([a-z0-9._-]+)#i', $css, $m);
		foreach (array_unique($m[1]) as $f) { $b = $get($base.'webfonts/'.$f); if ($b) { file_put_contents(FA_DIR.'/webfonts/'.$f, $b); $n++; } }
		file_put_contents(FA_DIR.'/css/all.min.css', $css);
		return ['ok' => true, 'fonts' => $n];
	}


	// ---------- Серверден тарту ----------
	function pull() {
		$r = api('pull.php', null, 300);
		if (!$r['json']) fail('no_connection', 502, ['detail' => $r['err']]);
		if (!@$r['json']['ok']) out($r['json'], 400);
		$j = $r['json'];
		$have = tables();
		q("SET FOREIGN_KEY_CHECKS = 0");

		// 1) Құрылым: жоқ кестелерді жасау, бар кестелерге жетіспейтін бағандарды қосу
		foreach ($j['schema'] as $t => $create) {
			if (!preg_match('/^[a-z0-9_]+$/i', $t)) continue;
			$create = preg_replace('/ AUTO_INCREMENT=\d+/', '', $create);
			// Жергілікті MariaDB ескірек болуы мүмкін: жаңа collation-дарды ортақ түріне ауыстырамыз
			$create = preg_replace('/utf8mb4_(0900|uca1400)_[a-z_]+/', 'utf8mb4_unicode_ci', $create);
			$create = preg_replace('/utf8mb3_uca1400_[a-z_]+/', 'utf8mb3_unicode_ci', $create);
			if (!in_array($t, $have)) { q($create); continue; }
			$lc = cols($t);
			foreach (explode("\n", $create) as $line) {
				if (preg_match('/^\s*`([^`]+)`\s+(.+?),?$/', $line, $m) && !isset($lc[$m[1]])) {
					try { q("ALTER TABLE `$t` ADD `{$m[1]}` ".rtrim($m[2], ',')); } catch (Throwable $e) {}
				}
			}
		}

		// 2) Анықтамалық деректер: толық ауыстыру (заказ/смена кестелеріне тимейді)
		q("START TRANSACTION");
		foreach ($j['data'] as $t => $list) {
			if (in_array($t, OWN_TABLES) || !preg_match('/^[a-z0-9_]+$/i', $t)) continue;
			if ($t == 'company_client') continue; // клиенттер тартылмайды (ескі сервер жіберсе де)
			$keep = [];
			q("DELETE FROM `$t`");
			$lc = cols($t);
			foreach (array_merge($list, $keep) as $row) {
				$f = []; $v = [];
				foreach ($row as $k => $val) if (isset($lc[$k])) { $f[] = "`$k`"; $v[] = sqlv($val); }
				if ($f) q("INSERT INTO `$t` (".implode(',', $f).") VALUES (".implode(',', $v).")");
			}
		}
		// Клиенттердің деректері кассада сақталмайды (user 2026-11-24): бұрын тартылғандарын өшіреміз,
		// кассада жаңадан жазылғандары (id >= 900000000) серверге жүктелу үшін қалады
		if (in_array('company_client', $have)) q("DELETE FROM company_client WHERE id < 900000000");
		q("COMMIT");
		// Кассада қосылған клиенттер серверден келгендермен қақтығыспасын
		if (in_array('company_client', tables())) q("ALTER TABLE company_client AUTO_INCREMENT = 900000000");
		q("SET FOREIGN_KEY_CHECKS = 1");
		ensure_local_cols();

		$s = settings(); $s['last_pull'] = date('Y-m-d H:i:s'); $s['pull_ver'] = APP_VER; save_settings($s);
		return ['ok' => true, 'pulled' => array_map('count', $j['data']), 'time' => $s['last_pull']];
	}


	// ---------- Серверге жүктеу ----------
	function push() {
		ensure_local_cols();
		// uuid жоқ жазбаларға uuid беру
		foreach (['retail_orders', 'retail_shifts', 'retail_orders_log'] as $t)
			if (in_array($t, tables())) foreach (rows("SELECT id FROM `$t` WHERE offline_uuid IS NULL") as $r) q("UPDATE `$t` SET offline_uuid = '".uuid()."' WHERE id = '".(int)$r['id']."'");

		// Төленген заказдар: жүктелмегендер + соңғы 3 күнде өзгергендер (хэш бойынша)
		$since = date('Y-m-d H:i:s', strtotime('-3 day'));
		$orders = rows("SELECT * FROM retail_orders WHERE paid = 1 AND (synced_at IS NULL OR ins_dt >= '$since' OR upd_dt >= '$since') ORDER BY id");
		$send = []; $hash = [];
		foreach ($orders as $o) {
			$item = order_item($o); $u = $item['uuid'];
			$h = md5(json_encode($item));
			if ($h === $o['sync_hash'] && $o['synced_at']) continue;
			$send[] = $item; $hash[$u] = [(int)$o['id'], $h];
		}

		$shifts = []; $shash = [];
		if (in_array('retail_shifts', tables())) foreach (rows("SELECT * FROM retail_shifts WHERE synced_at IS NULL OR sync_hash IS NULL OR upd_dt >= '$since'") as $sh) {
			$sid = (int)$sh['id'];
			$item = shift_item($sh); $u = $item['uuid']; $h = md5(json_encode($item));
			$old = row("SELECT sync_hash, synced_at FROM retail_shifts WHERE id = '$sid'");
			if ($old['synced_at'] && $old['sync_hash'] === $h) continue;
			$shifts[] = $item; $shash[$u] = [$sid, $h];
		}

		if (!$send && !$shifts) return ['ok' => true, 'sent' => 0, 'shifts' => 0];

		$done = 0; $sdone = 0; $errors = [];
		// 50-50 бөліп жібереміз, интернет баяу болса да бөлігі жетеді
		foreach (array_chunk($send ?: [null], 50) as $i => $chunk) {
			$payload = ['orders' => array_values(array_filter($chunk)), 'shifts' => $i == 0 ? $shifts : []];
			$r = api('push.php', $payload, 120);
			if (!$r['json'] || !@$r['json']['ok']) { $errors[] = $r['json']['error'] ?? ($r['err'] ?: 'http_'.$r['code']); break; }
			$now = date('Y-m-d H:i:s');
			foreach ($r['json']['orders'] as $u => $sid) if (isset($hash[$u])) {
				q("UPDATE retail_orders SET server_id = '".(int)$sid."', synced_at = '$now', sync_hash = '".$hash[$u][1]."' WHERE id = '".$hash[$u][0]."'"); $done++;
				// Ортақ нөмір: сервер басқа нөмір берсе (сол күні басқа точкада бар болған), кассада да сол нөмір
				if (isset($r['json']['nums'][$u])) {
					q("UPDATE retail_orders SET number = '".(int)$r['json']['nums'][$u]."' WHERE id = '".$hash[$u][0]."'");
					$h2 = md5(json_encode(order_item(row("SELECT * FROM retail_orders WHERE id = '".$hash[$u][0]."'"))));
					q("UPDATE retail_orders SET sync_hash = '$h2' WHERE id = '".$hash[$u][0]."'");
				}
			}
			foreach ($r['json']['shifts'] as $u => $sid) if (isset($shash[$u])) {
				q("UPDATE retail_shifts SET server_id = '".(int)$sid."', synced_at = '$now', sync_hash = '".$shash[$u][1]."' WHERE id = '".$shash[$u][0]."'"); $sdone++;
			}
			foreach ((array)@$r['json']['errors'] as $e) $errors[] = $e;
		}
		$s = settings(); if (!$errors) $s['last_push'] = date('Y-m-d H:i:s'); save_settings($s);
		return ['ok' => !$errors, 'sent' => $done, 'shifts' => $sdone, 'left' => count($send) - $done, 'errors' => $errors];
	}


	// Серверге жіберілетін заказ (хэш осыдан есептеледі, state() те дәл осылай есептейді)
	function order_item($o) {
		static $has_log = null;
		if ($has_log === null) $has_log = in_array('retail_orders_log', tables());
		$oid = (int)$o['id'];
		$prod = rows("SELECT * FROM retail_orders_products WHERE order_id = '$oid' ORDER BY id");
		foreach ($prod as &$p) unset($p['id'], $p['order_id']); unset($p);
		$log = [];
		if ($has_log) foreach (rows("SELECT * FROM retail_orders_log WHERE order_id = '$oid' ORDER BY id") as $l) {
			$l['uuid'] = $l['offline_uuid']; unset($l['id'], $l['order_id'], $l['offline_uuid']); $log[] = $l;
		}
		// Клиент: тек кассада жаңадан жазылғаны (серверден клиент деректері келмейді). Табылмаса client_id
		// жіберілмейді, сондықтан серверде бұрынғы клиенті өзгермейді
		$client = null;
		if ((int)@$o['client_id']) {
			$client = row("SELECT * FROM company_client WHERE id = '".(int)$o['client_id']."'");
			if ($client) unset($client['id'], $client['company_id'], $client['user_id']);
		}
		$ord = $o;
		unset($ord['id'], $ord['offline_uuid'], $ord['server_id'], $ord['synced_at'], $ord['sync_hash'], $ord['client_id']);
		return ['uuid' => $o['offline_uuid'], 'order' => $ord, 'products' => $prod, 'log' => $log, 'client' => $client];
	}

	function shift_item($sh) {
		$u = $sh['offline_uuid'];
		unset($sh['id'], $sh['offline_uuid'], $sh['server_id'], $sh['synced_at'], $sh['sync_hash']);
		return ['uuid' => $u, 'shift' => $sh];
	}

	// Жолды жергілікті кестеге жазу: тек бар бағандар; $id болса жаңарту
	function put_row($t, $data, $id = null) {
		static $cc = [];
		if (!isset($cc[$t])) $cc[$t] = cols($t);
		$set = [];
		foreach ($data as $k => $v) if ($k != 'id' && isset($cc[$t][$k])) $set[] = "`$k` = ".sqlv($v);
		if (!$set) return $id;
		if ($id) { q("UPDATE `$t` SET ".implode(', ', $set)." WHERE id = '".(int)$id."'"); return (int)$id; }
		q("INSERT INTO `$t` SET ".implode(', ', $set));
		return (int)mysqli_insert_id(db::$connect);
	}


	// ---------- Серверден соңғы заказдар мен сменалар ----------
	// Серверде (сайттағы кассада) жасалған заказдар, QR/сайт заказдары, курьер статустары, бұрынғы заказдар (тарих)
	// кассаға көшіріледі. Кассада өзгеріп, әлі жүктелмеген жазбаға тимейміз (алдымен push жүреді).
	function state() {
		$s = settings();
		// Тарих (бұрынғы заказдар) бітпесе, before_id жібереміз: бір шақыруда 300-ден, ең көбі 5 рет
		$hist_on = empty($s['hist_done']);
		$req = ['hash' => @$s['state_hash']];
		if ($hist_on) $req['before_id'] = (int)@$s['hist_before'];
		$r = api('state.php', $req, 90);
		if (!$r['json']) return ['ok' => false, 'error' => 'no_connection', 'detail' => $r['err']];
		if (!@$r['json']['ok']) return ['ok' => false, 'error' => @$r['json']['error'] ?: 'http_'.$r['code']];
		$j = $r['json'];
		ensure_local_cols();
		num_floor(@$j['num']);
		$have = tables();
		if (!in_array('retail_orders', $have)) return ['ok' => false, 'error' => 'no_local_tables'];
		$now = date('Y-m-d H:i:s');
		$res = ['ok' => true, 'orders' => 0, 'shifts' => 0, 'skipped' => 0, 'history' => 0];
		$hist = function ($j) use (&$res) {
			if (!array_key_exists('hist_next', $j)) return false;
			$x = import_orders((array)@$j['history']); $res['history'] += $x[0];
			$s = settings();
			if ((int)$j['hist_next'] > 0) $s['hist_before'] = (int)$j['hist_next']; else { $s['hist_done'] = true; unset($s['hist_before']); }
			save_settings($s);
			return (int)$j['hist_next'] > 0;
		};
		if (!empty($j['same'])) {
			$more = $hist($j);
		} else {
			$x = import_orders((array)@$j['orders']); $res['orders'] = $x[0]; $res['skipped'] = $x[1];
			$more = $hist($j);
		}
		for ($i = 0; $more && $i < 4; $i++) {
			$s = settings();
			$r2 = api('state.php', ['hash' => $j['hash'] ?? @$s['state_hash'], 'before_id' => (int)@$s['hist_before']], 90);
			if (!$r2['json'] || !@$r2['json']['ok']) break;
			$more = $hist($r2['json']);
		}
		if (!empty($j['same'])) { $s = settings(); $s['last_state'] = $now; save_settings($s); return $res + ['same' => true]; }
		$have_sh = in_array('retail_shifts', $have);
		q("START TRANSACTION");
		$sn = 0;
		if ($have_sh) foreach ((array)@$j['shifts'] as $it) {
			$u = (string)@$it['uuid'];
			if (!preg_match('/^[a-f0-9-]{36}$/', $u) || !is_array(@$it['shift'])) continue;
			$loc = row("SELECT * FROM retail_shifts WHERE offline_uuid = '".esc($u)."' LIMIT 1");
			if ($loc && $loc['synced_at'] && md5(json_encode(shift_item($loc))) !== $loc['sync_hash']) continue;
			$sh = $it['shift']; $sh['offline_uuid'] = $u;
			$id = put_row('retail_shifts', $sh, $loc ? (int)$loc['id'] : null);
			if (!$id) continue;
			$h = md5(json_encode(shift_item(row("SELECT * FROM retail_shifts WHERE id = '$id'"))));
			q("UPDATE retail_shifts SET server_id = ".sqlv(@$sh['server_id']).", synced_at = '$now', sync_hash = '$h' WHERE id = '$id'");
			$sn++;
		}
		q("COMMIT");
		$s = settings(); $s['state_hash'] = @$j['hash']; $s['last_state'] = $now; save_settings($s);
		$res['shifts'] = $sn;
		return $res;
	}

	// Ортақ нөмір (company.order_num_mode = 1): сервердегі бүгінгі ең үлкен нөмір. Касса коды (product::next_number_order)
	// offline_num кестесі болса, жаңа нөмірді одан кем бермейді. Режим бөлек болса кесте босайды.
	function num_floor($n) {
		q("CREATE TABLE IF NOT EXISTS offline_num (day_s DATETIME NOT NULL PRIMARY KEY, max_num INT NOT NULL DEFAULT 0) ENGINE=InnoDB");
		if (!is_array($n) || empty($n['s'])) { q("DELETE FROM offline_num"); return; }
		q("INSERT INTO offline_num (day_s, max_num) VALUES (".sqlv($n['s']).", '".(int)@$n['max']."') ON DUPLICATE KEY UPDATE max_num = GREATEST(max_num, VALUES(max_num))");
		q("DELETE FROM offline_num WHERE day_s < NOW() - INTERVAL 3 DAY");
	}

	// Серверден келген заказдарды жергілікті базаға жазу. Қайтарады: [жазылды, өткізілді]
	// Кассада өзгеріп, әлі жүктелмеген заказға тимейміз (push алдымен жүреді)
	function import_orders($list) {
		static $has_log = null;
		if ($has_log === null) $has_log = in_array('retail_orders_log', tables());
		$now = date('Y-m-d H:i:s');
		$n = 0; $skip = 0;
		q("START TRANSACTION");
		foreach ($list as $it) {
			$u = (string)@$it['uuid'];
			if (!preg_match('/^[a-f0-9-]{36}$/', $u) || !is_array(@$it['order'])) continue;
			$loc = row("SELECT * FROM retail_orders WHERE offline_uuid = '".esc($u)."' LIMIT 1");
			if ($loc && $loc['synced_at'] && md5(json_encode(order_item($loc))) !== $loc['sync_hash']) { $skip++; continue; }
			$ord = $it['order']; $ord['offline_uuid'] = $u;
			$id = put_row('retail_orders', $ord, $loc ? (int)$loc['id'] : null);
			if (!$id) continue;
			q("DELETE FROM retail_orders_products WHERE order_id = '$id'");
			foreach ((array)@$it['products'] as $p) if (is_array($p)) { $p['order_id'] = $id; put_row('retail_orders_products', $p); }
			if ($has_log) foreach ((array)@$it['log'] as $l) {
				$lu = (string)@$l['uuid'];
				if (!preg_match('/^[a-f0-9-]{36}$/', $lu) || row("SELECT id FROM retail_orders_log WHERE offline_uuid = '".esc($lu)."'")) continue;
				unset($l['uuid']); $l['offline_uuid'] = $lu; $l['order_id'] = $id;
				put_row('retail_orders_log', $l);
			}
			$h = md5(json_encode(order_item(row("SELECT * FROM retail_orders WHERE id = '$id'"))));
			q("UPDATE retail_orders SET server_id = ".sqlv(@$ord['server_id']).", synced_at = '$now', sync_hash = '$h' WHERE id = '$id'");
			$n++;
		}
		q("COMMIT");
		return [$n, $skip];
	}
