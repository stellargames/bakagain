meta:
  id: spell_data
  file-extension: dat
  endian: le
doc: This contains the actual spell data.
seq:
  - id: num_spells
    type: u2
  - id: spells
    type: spell
    repeat: expr
    repeat-expr: num_spells
types:
  spell:
    seq:
      - id: spell_name_offset
        type: s2
      - id: minimum_cost
        type: s2
      - id: maximum_cost
        type: s2
      - id: is_martial
        type: s2
      - id: targeting_type
        type: s2
      - id: effect_subject
        type: s2
        doc: |
          Polymorphic — its meaning depends on spell_kind (the field named targeting_type here):
          kind 5 = combat-grid tile effect id, kind 6 = the creature id to summon
          (44 spider, 56 Rusalki, 57 Shade), and for the visual kinds a sprite / VGA colour
          index used by the palette-flash, fade and particle-blast paths (Spell_RunAnimationEffect @0x6782f,
          1305-1330). Was documented as "color", which holds only for that last group.
      - id: animation_effect_type
        type: s2
      - id: object_id
        type: s2
        doc: object required to cast spell
      - id: calculation
        type: u2
        enum: spell_calculation
      - id: damage
        type: s2
      - id: duration
        type: s2
    enums:
      spell_calculation:
        0: non_cost_related
        1: fixed_amount
        2: cost_times_damage
        3: cost_times_duration
        4: combat_grid_element
        5: special_2
    instances:
      name:
        pos: spell_name_offset + 4 + _parent.num_spells * 22
        type: strz
        encoding: ASCII
