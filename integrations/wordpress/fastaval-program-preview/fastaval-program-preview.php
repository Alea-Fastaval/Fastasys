<?php
/**
 * Plugin Name: Fastaval Programme Preview
 * Description: Internal-only proof of concept for server-side FastaSys programme data and WordPress-owned templates.
 * Version: 0.1.0
 * Author: Fastaval IT
 * Requires PHP: 7.4
 */

namespace Fastaval\ProgrammePreview;

if (!defined('ABSPATH')) {
    exit;
}

const API_URL = 'https://fastasys.fastaval.dk/api/signup/activities';
const TYPES = ['Scenario', 'BoardGame', 'Quest', 'Junior'];
const LANGUAGES = ['Danish', 'English', 'DanishAndEnglish'];

/** Only the authenticated editor of an unpublished page can retrieve the pilot. */
function is_allowed(): bool {
    $page_id = get_queried_object_id();
    return $page_id > 0 && is_preview() && is_user_logged_in()
        && get_post_type($page_id) === 'page' && get_post_status($page_id) === 'draft'
        && current_user_can('edit_post', $page_id);
}

function localized($value): array {
    $value = is_array($value) ? $value : [];
    return [
        'da' => is_string($value['da'] ?? null) ? $value['da'] : '',
        'en' => is_string($value['en'] ?? null) ? $value['en'] : '',
    ];
}

/** Deliberately ignore all other upstream fields, including signup counts. */
function project(array $body): array {
    $activities = [];
    $ids = [];
    foreach (($body['activities'] ?? []) as $activity) {
        if (!is_array($activity) || !is_int($activity['id'] ?? null) || $activity['id'] <= 0
            || !in_array($activity['type'] ?? null, TYPES, true)) {
            continue;
        }
        $title = localized($activity['title'] ?? null);
        if (strpos($title['da'], '[TEST]') !== 0 && strpos($title['en'], '[TEST]') !== 0) {
            continue;
        }
        $ids[$activity['id']] = true;
        $activities[] = [
            'id' => $activity['id'], 'type' => $activity['type'], 'title' => $title,
            'description' => localized($activity['description'] ?? null),
            'contentWarnings' => localized($activity['contentWarnings'] ?? null),
            'minAge' => is_int($activity['minAge'] ?? null) ? $activity['minAge'] : null,
            'maxPlayersPerTeam' => is_int($activity['maxPlayersPerTeam'] ?? null) ? $activity['maxPlayersPerTeam'] : null,
            'playerLanguage' => in_array($activity['playerLanguage'] ?? null, LANGUAGES, true) ? $activity['playerLanguage'] : null,
        ];
    }
    $runs = [];
    foreach (($body['runs'] ?? []) as $run) {
        if (!is_array($run) || !is_int($run['activityId'] ?? null) || !isset($ids[$run['activityId']])
            || !is_string($run['startsAt'] ?? null) || !is_string($run['endsAt'] ?? null)) {
            continue;
        }
        $runs[] = ['activityId' => $run['activityId'], 'startsAt' => $run['startsAt'], 'endsAt' => $run['endsAt']];
    }
    return ['activities' => $activities, 'runs' => $runs];
}

function render(): string {
    if (!is_allowed()) {
        return '';
    }
    // Fixed HTTPS URL, no credentials, no redirects and no arbitrary URL parameter.
    // This temporary adapter is replaced by the authenticated programme API in #451.
    $response = wp_safe_remote_get(API_URL, [
        'timeout' => 12, 'redirection' => 0, 'sslverify' => true,
        'limit_response_size' => 2 * 1024 * 1024,
        'headers' => ['Accept' => 'application/json'],
    ]);
    $result = ['error' => true, 'activities' => [], 'runs' => []];
    if (!is_wp_error($response) && wp_remote_retrieve_response_code($response) === 200) {
        $body = json_decode(wp_remote_retrieve_body($response), true);
        if (is_array($body) && is_array($body['activities'] ?? null) && is_array($body['runs'] ?? null)) {
            $result = project($body);
        }
    }
    $json = wp_json_encode($result, JSON_HEX_TAG | JSON_HEX_AMP | JSON_HEX_APOS | JSON_HEX_QUOT);
    if (!is_string($json)) {
        return '';
    }
    return '<script type="application/json" id="fastaval-program-preview-data">' . $json . '</script>';
}

add_shortcode('fastaval_program_preview_data', __NAMESPACE__ . '\\render');
