<?php
// No WordPress installation required for this narrow adapter contract test.
define('ABSPATH', __DIR__);
$allowed = false;
$requests = 0;
$status = 200;
function get_queried_object_id() { return 25701; }
function is_preview() { return $GLOBALS['allowed']; }
function is_user_logged_in() { return $GLOBALS['allowed']; }
function get_post_type($id) { return 'page'; }
function get_post_status($id) { return $GLOBALS['published'] ?? false ? 'publish' : 'draft'; }
function current_user_can($permission, $id) { return $permission === 'edit_post' && $id === 25701 && $GLOBALS['allowed']; }
function add_shortcode($name, $function) { $GLOBALS['shortcode'] = $function; }
function wp_safe_remote_get($url, $args) {
    $GLOBALS['requests']++;
    if ($url !== 'https://fastasys.fastaval.dk/api/signup/activities' || !$args['sslverify'] || $args['redirection'] !== 0) throw new Exception('Unsafe request');
    return ['code' => $GLOBALS['status'], 'body' => json_encode($GLOBALS['fixture'])];
}
function is_wp_error($response) { return false; }
function wp_remote_retrieve_response_code($response) { return $response['code']; }
function wp_remote_retrieve_body($response) { return $response['body']; }
function wp_json_encode($data, $flags) { return json_encode($data, $flags); }
function expect($condition, $why) { if (!$condition) throw new Exception($why); }
require __DIR__ . '/../fastaval-program-preview/fastaval-program-preview.php';
$fixture = ['activities' => [], 'runs' => []];
foreach (['Scenario','BoardGame','Quest','Junior','System'] as $i => $type) {
    $fixture['activities'][] = ['id'=>$i+1,'type'=>$type,'title'=>['da'=>'[TEST] Dansk','en'=>'[TEST] English'],'description'=>['da'=>'</script><script>alert(1)</script>','en'=>'English detail'],'note'=>'internal','participants'=>['secret'],'minAge'=>12,'maxPlayersPerTeam'=>4,'playerLanguage'=>'DanishAndEnglish'];
    $fixture['runs'][] = ['activityId'=>$i+1,'startsAt'=>'2027-03-24T10:00:00Z','endsAt'=>'2027-03-24T11:00:00Z','playerSignups'=>7];
}
$fixture['activities'][] = ['id'=>6,'type'=>'Scenario','title'=>['da'=>'Real draft'],'note'=>'secret'];
$fixture['runs'][] = ['activityId'=>6,'startsAt'=>'2027-03-24T10:00:00Z','endsAt'=>'2027-03-24T11:00:00Z'];
expect(call_user_func($shortcode) === '', 'anonymous or normal page must get nothing');
expect($requests === 0, 'no request for anonymous user');
$allowed = true;
$published = true;
expect(call_user_func($shortcode) === '', 'published page must get nothing');
$published = false;
$html = call_user_func($shortcode);
expect(substr_count($html, '</script>') === 1, 'script injection must be escaped');
$payload = json_decode(substr($html, strpos($html, '>') + 1, -9), true);
expect(count($payload['activities']) === 4 && count($payload['runs']) === 4, 'four test categories; reject System/non-test');
expect($payload['activities'][0]['title']['en'] === '[TEST] English', 'English retained');
expect(!isset($payload['activities'][0]['note']) && !isset($payload['activities'][0]['participants']) && !isset($payload['runs'][0]['playerSignups']), 'allowlist only');
$status = 503;
expect(strpos(call_user_func($shortcode), '"error":true') !== false, 'upstream error explicit');
echo "All programme preview adapter checks passed.\n";
